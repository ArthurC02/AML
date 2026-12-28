import os
import signal
import sys
import tarfile
from pathlib import Path, PurePosixPath


def _matches(proc, tag, target):
    argv = (proc / "cmdline").read_bytes().split(b"\0")
    hit = any(os.path.basename(argv[i]) == b"colab" and argv[i + 1 : i + 4] == target for i in range(min(2, len(argv))))
    return hit and tag in (proc / "environ").read_bytes().split(b"\0")


def cleanup(runner_id, session):
    tag = os.fsencode("AML_RUNNER_ID=" + runner_id)
    target = [b"exec", b"-s", os.fsencode(session)]
    for proc in Path("/proc").glob("[0-9]*"):
        try:
            fd = os.pidfd_open(int(proc.name))
            try:
                if _matches(proc, tag, target):
                    signal.pidfd_send_signal(fd, signal.SIGKILL)
            finally:
                os.close(fd)
        except (FileNotFoundError, ProcessLookupError):
            continue


def check_archive(archive_path, names):
    required = dict.fromkeys(names, False)
    with tarfile.open(archive_path) as archive:
        for member in archive:
            path = str(PurePosixPath(member.name))
            if path in required:
                required[path] = member.isfile() and (member.size > 0 or path == "done.txt")
    missing = sorted(path for path, present in required.items() if not present)
    if missing:
        sys.exit("Missing or empty required file in completed archive: " + ", ".join(missing))


if __name__ == "__main__":
    if sys.argv[1] == "cleanup":
        cleanup(sys.argv[2], sys.argv[3])
    elif sys.argv[1] == "archive":
        check_archive(sys.argv[2], sys.argv[3:])
    else:
        sys.exit(64)
