"""Run the existing, independently pinned probe without racing its observations."""
from selectors import DefaultSelector, EVENT_READ
import subprocess
import time

BARRIERS = (
    (b"A pending, B unchanged. Restore network outside A now. Do not touch A.\n", "resume", "online"),
    (b"Both show the first revision. Edit only B with the return marker now.\n", "reply", "edited"),
    (b"Both open editors show the return revision. Check the server receipts separately.\n", None, None),
)


def observe(args, lab, case):
    """Only called after device reservation, arm-reconnection and probe hash checks."""
    end = time.monotonic() + 300
    with subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          stdin=subprocess.DEVNULL, bufsize=0, env={"PATH":"/usr/local/lib/android/sdk/platform-tools:/usr/bin:/bin"}) as process:
        try:
            with DefaultSelector() as select:
                select.register(process.stdout, EVENT_READ)
                for message, action, key in BARRIERS:
                    if not select.select(max(0, end-time.monotonic())) or process.stdout.readline(192) != message:
                        raise RuntimeError("missing or out-of-order Android observation")
                    if action and lab(action) != {key: case}:
                        raise RuntimeError("unexpected journey response")
            if process.wait(timeout=max(0, end-time.monotonic())) or process.stdout.read(1):
                raise RuntimeError("incomplete Android observation")
        finally:
            if process.poll() is None:
                process.kill()
