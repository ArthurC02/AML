import json
import math
import sys
import time
from pathlib import Path

import torch
from transformers import AutoModelForTokenClassification, get_linear_schedule_with_warmup


def progress(step, loss, timing):
    steps, started = timing
    if step % 20 == 0:
        print(f"step {step}/{steps} loss {loss.item():.4f} {time.time() - started:.0f}s", flush=True)


class Training:
    def __init__(self, ner):
        epochs = int(sys.argv[1]) if len(sys.argv) > 1 else 3
        start = sys.argv[2] if len(sys.argv) > 2 else ner.BASE
        lr = float(sys.argv[3]) if len(sys.argv) > 3 else 5e-5
        dropout = float(sys.argv[4]) if len(sys.argv) > 4 else None
        positions = int(sys.argv[5]) if len(sys.argv) > 5 else None
        bio_weight = float(sys.argv[6]) if len(sys.argv) > 6 else 0.0
        role_weight = float(sys.argv[7]) if len(sys.argv) > 7 else 0.0
        ascii_requested = len(sys.argv) > 8
        assert len(sys.argv) <= 9 and (not ascii_requested or sys.argv[8] == "ascii-lower"), "Unknown NER input option"
        start_config = json.loads(Path(start, "config.json").read_text(encoding="utf8"))
        ascii_lower = start_config.get("aml_ner_ascii_lower", False)
        assert type(ascii_lower) is bool, "NER ASCII input flag must be boolean"
        ascii_lower = ascii_requested or ascii_lower
        assert math.isfinite(bio_weight) and 0 <= bio_weight <= 1, "BIO penalty weight must be in [0, 1]"
        assert math.isfinite(role_weight) and 0 <= role_weight <= 1, "Entity role loss weight must be in [0, 1]"
        if dropout is not None:
            assert 0 <= dropout < 1, "Dropout must be in [0, 1)"
        self.ner, self.epochs, self.lr, self.start = ner, epochs, lr, start
        self.lower, self.bio, self.role = ascii_lower, bio_weight, role_weight
        self.dropout, self.positions, self.start_config = dropout, positions, start_config

    def setup(self):
        ner = self.ner
        dropout, positions, start = self.dropout, self.positions, self.start
        regularization = (
            {} if dropout is None else {"hidden_dropout_prob": dropout, "attention_probs_dropout_prob": dropout}
        )
        train, dev = ner.load("train", self.lower), ner.load("dev", self.lower)
        if start != ner.BASE:
            assert self.start_config["label2id"] == ner.L2I, "Starting checkpoint has different labels"
        model = (
            AutoModelForTokenClassification.from_pretrained(
                start,
                num_labels=len(ner.LABELS),
                id2label=dict(enumerate(ner.LABELS)),
                label2id=ner.L2I,
                **regularization,
            )
            .to(ner.DEV)
            .train()
        )
        positions = model.config.max_position_embeddings if positions is None else positions
        ner.resize_positions(model, positions)
        model.config.training_bio_penalty_weight = self.bio
        model.config.training_entity_role_loss_weight = self.role
        model.config.aml_ner_ascii_lower = self.lower
        ner.tok.model_max_length = positions
        batch_size = 8 * 512 // positions
        if dropout is not None:
            assert model.bert.embeddings.dropout.p == dropout, "Requested dropout was not applied"
        self.model, self.batch_size, self.positions = model, batch_size, positions
        self.log_setup()
        return train, dev

    def log_setup(self):
        model, batch_size, positions = self.model, self.batch_size, self.positions
        epochs, start, lr = self.epochs, self.start, self.lr
        bio_weight, role_weight, ascii_lower = self.bio, self.role, self.lower
        print(
            "training_setup",
            json.dumps(
                {
                    "epochs": epochs,
                    "start": start,
                    "lr": lr,
                    "dropout": model.config.hidden_dropout_prob,
                    "max_position_embeddings": positions,
                    "batch_size": batch_size,
                    "bio_penalty_weight": bio_weight,
                    "entity_role_loss_weight": role_weight,
                    "ner_ascii_lower": ascii_lower,
                    "model_training": model.training,
                    "embedding_dropout_training": model.bert.embeddings.dropout.training,
                }
            ),
            flush=True,
        )

    def update(self, ids, att, lab):
        ner, model = self.ner, self.model
        bio_weight, role_weight = self.bio, self.role
        labels = lab.to(ner.DEV)
        output = model(input_ids=ids.to(ner.DEV), attention_mask=att.to(ner.DEV), labels=labels)
        loss = output.loss
        if bio_weight:
            loss = loss + bio_weight * ner.bio_penalty(output.logits, labels)
        if role_weight:
            loss = loss + role_weight * ner.entity_role_loss(output.logits, labels)
        loss.backward()
        torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
        self.opt.step()
        self.sch.step()
        self.opt.zero_grad()
        self.step += 1
        if self.step == 1 and ner.DEV == "cuda":
            print(
                "first_batch_gpu",
                json.dumps(
                    {
                        "shape": list(ids.shape),
                        "peak_allocated_bytes": torch.cuda.max_memory_allocated(),
                        "model_training": model.training,
                        "bio_penalty_weight": bio_weight,
                        "entity_role_loss_weight": role_weight,
                    }
                ),
                flush=True,
            )
        progress(self.step, loss, (self.steps, self.t0))

    def fit(self):
        train, dev = self.setup()
        ner, model = self.ner, self.model
        self.steps = self.epochs * math.ceil(
            sum(len(ner.windows(len(i), self.positions)) for i, _ in train) / self.batch_size
        )
        self.opt = torch.optim.AdamW(model.parameters(), lr=self.lr, weight_decay=0.01)
        self.sch = get_linear_schedule_with_warmup(self.opt, int(0.1 * self.steps), self.steps)
        best, self.step, self.t0 = -1, 0, time.time()
        for ep in range(self.epochs):
            best = self.epoch(ep, train, dev, best)
        print("TRAINING_COMPLETE", json.dumps({"best_dev_F1": best}), flush=True)

    def epoch(self, ep, train, dev, best):
        ner, model = self.ner, self.model
        assert model.training, "Optimizer batches require training mode"
        for _, ids, att, lab in ner.batches(train, self.batch_size, True, self.positions):
            self.update(ids, att, lab)
        r = ner.evaluate(model, dev)
        print(f"epoch {ep + 1} dev", json.dumps(r), flush=True)
        if r["F1"] > best:
            best = r["F1"]
            model.save_pretrained(ner.OUT)
            ner.tok.save_pretrained(ner.OUT)
        return best
