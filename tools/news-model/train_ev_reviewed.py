import json
import math
import random
import sys
import time
from pathlib import Path

import numpy as np
import torch
from transformers import AutoModelForSequenceClassification, get_linear_schedule_with_warmup

sys.path.insert(0, str(Path(__file__).parent))
import train_ev as ev
from event_supervision import entity_mask_draws
from reviewed_inputs import evaluate, masking, masks, reviewed_data, sha, training_loss, vocabulary
from reviewed_inputs import verify_supervision as verify_supervision


class ReviewedTraining:
    def __init__(self, epochs, start, lr):
        random.seed(0)
        torch.manual_seed(0)
        original = ev.load("train", reviewed_training=True)
        masked = ev.load("train", mask_entity=True, reviewed_training=True)
        dev = ev.load("dev")
        assert len(original) == len(masked) and all(a[2] == b[2] for a, b in zip(original, masked, strict=False))
        labels = vocabulary(start, original)
        metadata = json.loads(Path("job.json").read_text()) if Path("job.json").exists() else {}
        self.original, self.masked, self.dev = original, masked, dev
        self.eligible = masking(metadata, Path("data/ev-train.jsonl"))
        self.case_only, self.case_heads, self.unknown_cells = masks(metadata, labels, len(original))
        reviewed_data(metadata)
        self.metadata, self.labels, self.epochs, self.lr = metadata, labels, epochs, lr
        self.start_model(start)

    def start_model(self, start):
        mask_present_only = self.eligible is not None
        metadata = self.metadata
        model = AutoModelForSequenceClassification.from_pretrained(start).to(ev.DEV).train()
        output = Path(ev.OUT)
        diagnostics = output / "diagnostics"
        diagnostics.mkdir(parents=True, exist_ok=True)
        model.config.training_entity_mask_probability = 0.5
        model.config.training_mask_present_only = mask_present_only
        model.config.training_target_contrast_weight = 0.0
        model.config.training_reviewed_gold = bool(metadata.get("event_reviewed_gold"))
        model.config.training_data_sha256 = sha("data/ev-train.jsonl")
        self.model, self.output, self.diagnostics = model, output, diagnostics

    def save(self, directory, epoch):
        model = self.model
        model.config.training_selected_epoch = epoch
        model.save_pretrained(directory)
        ev.tok.save_pretrained(directory)

    def measure(self, epoch):
        model, dev, labels, diagnostics = self.model, self.dev, self.labels, self.diagnostics
        score, probabilities, gold = evaluate(model, dev, labels)
        np.savez_compressed(
            diagnostics / (f"epoch-{epoch:02d}.npz"),
            probabilities=probabilities.numpy(),
            gold=gold.numpy(),
            labels=np.array(labels),
        )
        (diagnostics / (f"epoch-{epoch:02d}.json")).write_text(
            json.dumps({"epoch": epoch, "dev": score, "dev_data_sha256": sha("data/ev-dev.jsonl")})
        )
        return score

    def initial_score(self):
        metadata = self.metadata
        initial = self.measure(0)
        if metadata.get("reviewed_gold_parent_counts") is not None:
            assert [initial[k] for k in ("tp", "fp", "fn")] == metadata["reviewed_gold_parent_counts"]
            assert initial["threshold"] == metadata["reviewed_gold_parent_threshold"]
        print("initial_reviewed_gold_dev", json.dumps(initial), flush=True)
        self.save(self.output, 0)
        return initial["F1"]

    def setup(self):
        epochs, lr = self.epochs, self.lr
        original, eligible, model = self.original, self.eligible, self.model
        mask_present_only = eligible is not None
        steps = epochs * math.ceil(len(original) / 16)
        optimizer = torch.optim.AdamW(model.parameters(), lr=lr, weight_decay=0.01)
        schedule = get_linear_schedule_with_warmup(optimizer, int(0.1 * steps), steps)
        print(
            "training_setup",
            json.dumps(
                {
                    "stage": "reviewed train labels, ordinary CLS",
                    "epochs": epochs,
                    "lr": lr,
                    "rows": len(original),
                    "training_entity_mask_probability": 0.5,
                    "mask_present_only": mask_present_only,
                    "mask_eligible_rows": len(original) if eligible is None else sum(eligible),
                    "auxiliary_weight": 0.0,
                    "target_contrast_weight": 0.0,
                    "pooling": "cls",
                    "model_training": model.training,
                    "embedding_dropout_training": model.bert.embeddings.dropout.training,
                    "per_epoch_dev_predictions_saved": True,
                    "last_trained_checkpoint_saved": True,
                    "inference_input": "unchanged CLS mention-marker pairs",
                }
            ),
            flush=True,
        )
        self.optimizer, self.schedule, self.steps = optimizer, schedule, steps
        self.step, self.t0 = 0, time.time()

    def update(self, indexes, chunk):
        model, labels = self.model, self.labels
        case_only, case_heads, unknown_cells = self.case_only, self.case_heads, self.unknown_cells
        assert model.training and model.bert.embeddings.dropout.training
        features, gold = ev.encode(chunk, labels)
        logits = ev.event_logits(model, features)
        targets = gold.to(logits.device)
        assert targets.device == logits.device
        loss = training_loss(
            logits,
            targets,
            case_only[indexes] if case_only is not None else None,
            case_heads,
            unknown_cells[indexes] if unknown_cells is not None else None,
        )
        assert torch.isfinite(loss)
        loss.backward()
        torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0, error_if_nonfinite=True)
        self.optimizer.step()
        self.schedule.step()
        self.optimizer.zero_grad()
        self.step += 1
        self.progress(features, loss)
        return loss.item()

    def progress(self, features, loss):
        step, steps, model, t0 = self.step, self.steps, self.model, self.t0
        if step == 1 and ev.DEV == "cuda":
            print(
                "first_batch_gpu",
                json.dumps(
                    {
                        "shape": list(features["input_ids"].shape),
                        "peak_allocated_bytes": torch.cuda.max_memory_allocated(),
                        "model_training": model.training,
                    }
                ),
                flush=True,
            )
        if step % 20 == 0:
            print(f"step {step}/{steps} loss {loss.item():.4f} {time.time() - t0:.0f}s", flush=True)

    def epoch(self, epoch):
        original, masked, eligible = self.original, self.masked, self.eligible
        self.model.train()
        order = list(range(len(original)))
        random.shuffle(order)
        seen = masked_count = 0
        loss_sum = 0.0
        for at in range(0, len(order), 16):
            indexes = order[at : at + 16]
            mask = entity_mask_draws(indexes, eligible)
            chunk = [masked[i] if m else original[i] for i, m in zip(indexes, mask, strict=False)]
            loss_sum += self.update(indexes, chunk) * len(indexes)
            seen += len(indexes)
            masked_count += sum(mask)
        assert seen == len(original)
        print(
            "reviewed_gold_epoch",
            json.dumps(
                {"epoch": epoch + 1, "rows": seen, "masked_rows": masked_count, "mean_training_BCE": loss_sum / seen}
            ),
            flush=True,
        )
        return masked_count

    def checkpoint(self, epoch, best, best_epoch):
        score = self.measure(epoch)
        print("epoch", epoch, "dev", json.dumps(score), flush=True)
        self.save(self.output / "last-epoch", epoch)
        if score["F1"] > best:
            best = score["F1"]
            best_epoch = epoch
            self.save(self.output, epoch)
        return best, best_epoch

    def fit(self):
        best = self.initial_score()
        self.setup()
        best_epoch = total_masked = 0
        epochs = self.epochs
        for epoch in range(epochs):
            total_masked += self.epoch(epoch)
            best, best_epoch = self.checkpoint(epoch + 1, best, best_epoch)
        summary = {
            "best_dev_F1": best,
            "best_epoch": best_epoch,
            "last_epoch": epochs,
            "masked_rows": total_masked,
            "unchanged_inference_input": True,
            "dev_only_selection": True,
            "per_epoch_dev_predictions_saved": True,
            "last_trained_checkpoint_saved": True,
        }
        print("TRAINING_COMPLETE", json.dumps(summary), flush=True)
        return summary


def train(epochs, start, lr):
    assert 1 <= epochs <= 20 and 0 < lr <= 1e-3
    return ReviewedTraining(epochs, start, lr).fit()


if __name__ == "__main__":
    assert len(sys.argv) == 5 and sys.argv[4] == "entity-mask"
    train(int(sys.argv[1]), sys.argv[2], float(sys.argv[3]))
