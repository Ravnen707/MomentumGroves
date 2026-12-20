"""WSL process transport and journal. The playbook owns dependencies."""
import json
import os
from pathlib import Path
import selectors
import signal
import subprocess
import sys
import time
import uuid
from datetime import datetime, timezone

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
LOGS = HERE / "practice"


def now():
    return datetime.now(timezone.utc)


def record(run, mode, job, start, state, code=None, detail=""):
    end = now()
    event = dict(run=run, profile=mode, job=job, state=state, code=code, detail=detail,
                 started=start.isoformat(), ended=None if state == "Running" else end.isoformat(),
                 seconds=round((end - start).total_seconds(), 3))
    with (LOGS / (run + ".batch.jsonl")).open("a", encoding="utf8") as output:
        output.write(json.dumps(event) + "\n")


def command(job, run, mode):
    args = [os.environ["MG_HOST"], os.environ["MG_DLL"], job, run, mode, os.environ["MG_ROOT"]]
    if job in ("select", "restore"):
        args.append(os.environ["MG_SELECTION"])
    return args


def orchestrate(run, mode, action):
    args = dict(execution=run, profile=mode, workflow=action)
    cancel = LOGS / (run + ".cancel")
    deadline = time.monotonic() + 2400
    with subprocess.Popen(["ansible-playbook", "Playbooks/batch.yml", "-e", json.dumps(args)],
                          start_new_session=True, stdin=subprocess.DEVNULL) as play:
        while play.poll() is None:
            if time.monotonic() >= deadline or cancel.exists():
                cancel.touch()
                try:
                    play.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    try:
                        os.killpg(play.pid, signal.SIGKILL)
                    except ProcessLookupError:
                        pass
                return 76, "Cancellation requested. Check publication history before retrying."
            time.sleep(.25)
        if cancel.exists():
            return 76, "Cancelled. Check the last completed job."
        if play.returncode:
            return play.returncode, "Check failed jobs, local inventory and Ansible configuration."
        # A zero exit can also mean the inventory matched no hosts.
        with (LOGS / (run + ".batch.jsonl")).open(encoding="utf8") as journal:
            final = json.loads(journal.readlines()[-1])
        if (final.get("job"), final.get("state"), final.get("code")) != ("report", "Successful", 0):
            return 70, "Missing successful Ansible report. Check inventory and execution history."
        return 0, "Completed"


def reserve(run, mode, action):
    # The Windows process owns the filesystem reservation across every Ansible invocation.
    lease = "restore-lease" if action == "restore" else "lease"
    with subprocess.Popen(command(lease, run, mode), cwd=ROOT, stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL) as owner:
        try:
            with selectors.DefaultSelector() as selector:
                selector.register(owner.stdout, selectors.EVENT_READ)
                if not selector.select(25):
                    return 70, "Windows reservation timed out. Check WSL interop."
            line = owner.stdout.readline().strip()
            if line != b"READY":
                if owner.wait(timeout=5) == 75:
                    return 75, "Category busy or lock unavailable."
                return 10, "Check Windows .NET, Batch output, local NTFS paths and permissions."
            return orchestrate(run, mode, action)
        finally:
            owner.stdin.close()
            try:
                owner.wait(timeout=5)
            except subprocess.TimeoutExpired:
                owner.kill()


def launch(run, mode, action, windows_host, windows_dll, selection=""):
    if action not in ("backup", "check", "restore"):
        return 10
    os.chdir(HERE)
    os.environ["MG_SELECTION"] = selection
    LOGS.mkdir(exist_ok=True)
    (LOGS / (run + ".batch.jsonl")).touch(exist_ok=False)
    start = now()
    record(run, mode, "controller", start, "Running", detail=action)
    try:
        os.environ["ANSIBLE_CONFIG"] = str(HERE / "ansible.cfg")
        os.environ["ANSIBLE_ROLES_PATH"] = str(HERE / "Roles")
        os.environ["MG_HOST"] = subprocess.check_output(
            ["wslpath", "-u", windows_host], text=True, timeout=10).strip()
        os.environ["MG_DLL"] = windows_dll
        os.environ["MG_ROOT"] = subprocess.check_output(
            ["wslpath", "-w", str(ROOT)], text=True, timeout=10).strip()
        code, detail = reserve(run, mode, action)
    except (OSError, subprocess.SubprocessError):
        code, detail = 71, "Check ansible-playbook, wslpath and Windows .NET access."
    except (ValueError, IndexError, AttributeError):
        code, detail = 70, "Invalid execution report. Check the Ansible journal."
    record(run, mode, "controller", start, "Failed" if code else "Successful", code, detail)
    return code


def stage(run, mode, name, decision):
    start = now()
    if decision == "skip":
        record(run, mode, name, start, "Skipped", detail="Prerequisite failed")
        return 0
    record(run, mode, name, start, "Running")
    if name == "report":
        successful = decision == "successful"
        record(run, mode, name, start, "Successful" if successful else "Failed",
               0 if successful else 1, "Workflow " + decision)
        return 0
    code, detail = 70, "Check Windows .NET, Batch output and WSL interop."
    try:
        result = subprocess.run(command(name, run, mode), cwd=ROOT, capture_output=True, timeout=1800)
        if result.returncode == 76 and not result.stdout:
            raise subprocess.TimeoutExpired(name, 1800)
        data = json.loads(result.stdout.decode("utf-8-sig"))
        if (type(data["code"]) is int and result.returncode == data["code"] and
                data["job"] == name and isinstance(data["detail"], str) and data["detail"].strip()):
            code, detail = result.returncode, data["detail"]
    except subprocess.TimeoutExpired:
        (LOGS / (run + ".cancel")).touch()
        code, detail = 76, "Job timed out. Check publication history."
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
        pass
    record(run, mode, name, start, "Successful" if code == 0 else "Failed", code, detail)
    print(json.dumps(dict(code=code, job=name)))
    return code


if __name__ == "__main__":
    operation, execution, profile, *options = sys.argv[1:]
    if uuid.UUID(hex=execution).hex != execution or profile not in ("practice", "fault", "live"):
        sys.exit(10)
    sys.exit({"launch": launch, "stage": stage}[operation](execution, profile, *options))
