import hashlib
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import train_ev_reviewed as trainer


class SmokeComplete(Exception):
    pass


def _sha(path):
    with Path(path).open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def _make_step_hook(original_step, state):
    def step(optimizer, *args, **kwargs):
        params = [p for group in optimizer.param_groups for p in group["params"]]
        assert all(p.device.type == "cuda" for p in params)
        assert all(p.grad is None or torch.isfinite(p.grad).all().item() for p in params)
        assert any(p.grad is not None and p.grad.abs().sum().item() > 0 for p in params)
        value = original_step(optimizer, *args, **kwargs)
        state["steps"] += 1
        assert all(torch.isfinite(p).all().item() for p in params)
        print("GPU_SMOKE_OPTIMIZER_STEP", state["steps"], flush=True)
        if state["steps"] == 2:
            raise SmokeComplete
        return value

    return step


def _run_smoke(original_step, state, sources):
    try:
        trainer.train(3, "models/ev-start", 1e-5)
    except SmokeComplete:
        pass
    else:
        raise AssertionError("GPU smoke did not stop after two optimizer calls")
    assert state["steps"] == 2 and state["mask_calls"] == 32
    assert all(_sha(name) == digest for name, digest in sources.items())
    payload = {
        "optimizer_calls": state["steps"],
        "device": "cuda",
        "finite_model_gradients_and_parameters": True,
        "unmasked_and_mixed_mask_batches": True,
        "peak_allocated_bytes": torch.cuda.max_memory_allocated(),
        "job_inputs_and_parent_unchanged": True,
        "not_a_trained_candidate": True,
        "trainer_sha256": sources["train_ev_reviewed.py"],
    }
    print("GPU_SMOKE_PASSED " + json.dumps(payload), flush=True)


def main():
    global torch
    ev, torch = trainer.ev, trainer.torch
    assert ev.DEV == "cuda" and torch.cuda.is_available()
    names = (
        "data/ev-train.jsonl",
        "data/ev-dev.jsonl",
        "models/ev-start/model.safetensors",
        "train_ev_reviewed.py",
        "reviewed_inputs.py",
    )
    sources = {name: _sha(name) for name in names}
    ev.OUT = "models/ev-gpu-smoke"
    originals = (trainer.random.shuffle, trainer.random.random, torch.optim.AdamW.step)
    state = {"mask_calls": 0, "steps": 0}

    def masks():
        state["mask_calls"] += 1
        return 0.9 if state["mask_calls"] <= 16 or state["mask_calls"] % 2 else 0.1

    trainer.random.shuffle = lambda _values: None
    trainer.random.random = masks
    torch.optim.AdamW.step = _make_step_hook(originals[2], state)
    try:
        _run_smoke(originals[2], state, sources)
    finally:
        trainer.random.shuffle, trainer.random.random, torch.optim.AdamW.step = originals


if __name__ == "__main__":
    main()
