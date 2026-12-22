"""WSL process transport and journal. The playbook owns dependencies."""
import json
import os
from pathlib import Path
import select
import selectors
import tempfile
import signal
import subprocess
import sys
import time
import uuid
from datetime import datetime, timezone

CONTEXT = {}
HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
LOGS = HERE / "practice"
OPERATIONS = ("health", "integrity", "export", "audit")
PROBES = ("probe", "probe-restore", *("probe-" + job for job in OPERATIONS))


def now():
    return datetime.now(timezone.utc)


def record(run, mode, job, start, state, code=None, detail="", checks=None):
    end = now()
    event = dict(run=run, profile=mode, job=job, state=state, code=code, detail=detail,
                 started=start.isoformat(), ended=None if state == "Running" else end.isoformat(),
                 seconds=round((end - start).total_seconds(), 3))
    if job == "controller" and CONTEXT:
        event["context"] = CONTEXT
    if checks:
        event["checks"] = checks
    with (LOGS / (run + ".batch.jsonl")).open("a", encoding="utf8") as output:
        output.write(json.dumps(event) + "\n")


def command(job, run, mode):
    args = [os.environ["MG_HOST"], os.environ["MG_DLL"], job, run, mode, os.environ["MG_ROOT"]]
    if job in ("select", "restore", "probe-input"):
        args.append(os.environ["MG_SELECTION"] or "-")
    return args


def forward_events(run, offset):
    """Relay complete validation events while Ansible is still checking prerequisites."""
    with (LOGS / (run + ".batch.jsonl")).open(encoding="utf8") as journal:
        journal.seek(offset)
        while True:
            line = journal.readline()
            if not line.endswith("\n"):
                return offset
            print("MG_EVENT " + line, end="", flush=True)
            offset = journal.tell()


def orchestrate(run, mode, action, relay=None):
    args = dict(execution=run, profile=mode, workflow=action,
                predecessors=CONTEXT.get("Parents", []), chain=CONTEXT.get("Chain", run))
    cancel = LOGS / (run + ".cancel")
    probing = action in PROBES
    deadline = time.monotonic() + (120 if probing else 2400)
    with subprocess.Popen(["ansible-playbook", "Playbooks/batch.yml", "-e", json.dumps(args)],
                          start_new_session=True, stdin=subprocess.DEVNULL,
                          stdout=subprocess.DEVNULL if probing else None) as play:
        while play.poll() is None:
            if probing:
                relay()
                if select.select([sys.stdin], [], [], 0)[0] and b"cancel" in sys.stdin.buffer.readline():
                    cancel.touch()
            if time.monotonic() >= deadline or cancel.exists():
                timed_out = not cancel.exists() or cancel.with_suffix(".timeout").exists()
                if timed_out:
                    cancel.with_suffix(".timeout").touch()
                cancel.touch()
                try:
                    play.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    try:
                        os.killpg(play.pid, signal.SIGKILL)
                    except ProcessLookupError:
                        pass
                if timed_out:
                    return 77, "Workflow timed out. Check publication history."
                return 76, "Cancellation requested. Check publication history before retrying."
            time.sleep(.25)
        if cancel.with_suffix(".timeout").exists():
            return 77, "Workflow timed out. Check publication history."
        if cancel.exists():
            return 76, "Cancelled. Check the last completed job."
        with (LOGS / (run + ".batch.jsonl")).open(encoding="utf8") as history:
            if any(json.loads(line).get("code") == 77 for line in history):
                return 77, "Stage timed out. Check the last completed job."
        if play.returncode:
            return play.returncode, "Check failed jobs, local inventory and Ansible configuration."
        # A zero exit can also mean the inventory matched no hosts.
        with (LOGS / (run + ".batch.jsonl")).open(encoding="utf8") as journal:
            final = json.loads(journal.readlines()[-1])
        if (final.get("run") != run or final.get("profile") != mode or not final.get("ended")
                or (final.get("job"), final.get("state"), final.get("code")) != ("report", "Successful", 0)):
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
    if action not in ("backup", "check", "restore", *OPERATIONS, *PROBES):
        return 10
    os.chdir(HERE)
    offset = 0

    def relay():
        nonlocal offset
        offset = forward_events(run, offset)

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
        if action in PROBES or action in OPERATIONS:
            code, detail = orchestrate(run, mode, action, relay)
        else:
            code, detail = reserve(run, mode, action)
    except (OSError, subprocess.SubprocessError):
        code, detail = 71, "Check ansible-playbook, wslpath and Windows .NET access."
    except (ValueError, IndexError, AttributeError):
        code, detail = 70, "Invalid execution report. Check the Ansible journal."
    record(run, mode, "controller", start, "Failed" if code else "Successful", code, detail)
    if action in PROBES:
        relay()
    return code


def validated_checks(name, data):
    """Reject missing, incomplete or contradictory success reports before the role evaluates them."""
    checks = data.get("checks", [])
    if not isinstance(checks, list) or not checks:
        if data["code"] != 0:
            return []
        raise ValueError()
    for item in checks:
        if (not isinstance(item, dict) or item["State"] not in ("Passed", "Warning", "Failed", "Violation", "Incomplete")
                or not isinstance(item["Name"], str) or not isinstance(item["Detail"], str)
                or type(item["Count"]) is not int or item["Count"] < 0
                or not isinstance(item["Identifiers"], list)
                or any(not isinstance(key, str) for key in item["Identifiers"])):
            raise ValueError()
    if data["code"] == 0:
        if any(item["State"] not in ("Passed", "Warning") for item in checks):
            raise ValueError()
        expected = {"audit": "Assessment", "health": "Assessment", "integrity": "Assessment", "export": "Published"}
        summary = checks[-1]
        if (len(checks) < 2 or summary["Name"] != expected[name]
                or len({item["Name"] for item in checks}) != len(checks)):
            raise ValueError()
        warnings = any(item["State"] == "Warning" for item in checks[:-1])
        if summary["State"] != ("Warning" if warnings else "Passed"):
            raise ValueError()
        if name == "export" and (warnings or summary["Count"] != len(checks) - 1):
            raise ValueError()
    return checks


def successful_parent(events, parent, profile, chain, plans):
    """Recheck the exact completed attempt before Ansible starts a dependent workflow."""
    if len(events) < 2 or any(e.get("run") != parent or e.get("profile") != profile for e in events):
        return False
    first, last = events[0], events[-1]
    context = first.get("context") or {}
    action = first.get("detail")
    if (action not in (*OPERATIONS, "backup") or context.get("Chain") != chain
            or context != last.get("context") or first.get("job") != "controller"
            or first.get("state") != "Running" or first.get("ended") is not None or first.get("code") is not None
            or last.get("job") != "controller" or any(e.get("job") == "controller" for e in events[1:-1])):
        return False
    stages = [e for e in events[1:-1] if e.get("state") != "Running"]
    if ([e.get("job") for e in stages] != plans[action] + ["report"] or events[-2] != stages[-1]
            or any(e.get("state") != "Successful" or type(e.get("code")) is not int
                   or e["code"] != 0 or not e.get("ended") for e in [*stages, last])):
        return False
    if action in OPERATIONS:
        validated_checks(action, stages[-2])
    return True


def stage(run, mode, name, decision):
    start = now()
    if "MG_PROBE_DIR" in os.environ and name not in ("probe-paths", "probe-source", "probe-input", *PROBES, "report"):
        return 10
    if decision == "skip":
        record(run, mode, name, start, "Skipped", detail="Prerequisite failed")
        return 0
    record(run, mode, name, start, "Running")
    if name == "report":
        successful = decision == "successful"
        record(run, mode, name, start, "Successful" if successful else "Failed",
               0 if successful else 1, "Workflow " + decision)
        return 0
    checks = []
    code, detail = 70, "Check Windows .NET, Batch output and WSL interop."
    try:
        limit = 60 if name.startswith("probe-") else 1800
        result = subprocess.run(command(name, run, mode), cwd=ROOT, capture_output=True, timeout=limit)
        if result.returncode == 76:
            if not (LOGS / (run + ".cancel")).exists():
                raise subprocess.TimeoutExpired(name, limit)
            # The watchdog can exit before the executable writes its JSON result.
            code, detail = 76, "Cancellation requested. Check publication history."
        data = json.loads(result.stdout.decode("utf-8-sig"))
        if (type(data["code"]) is int and result.returncode == data["code"] and
                data["job"] == name and isinstance(data["detail"], str) and data["detail"].strip()):
            if name in OPERATIONS:
                checks = validated_checks(name, data)
            code, detail = result.returncode, data["detail"]
    except subprocess.TimeoutExpired:
        (LOGS / (run + ".timeout")).touch()
        (LOGS / (run + ".cancel")).touch()
        code, detail = 77, "Job timed out. Check publication history."
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError):
        pass
    if code == 76 and (LOGS / (run + ".timeout")).exists():
        code, detail = 77, "Job timed out. Check publication history."
    record(run, mode, name, start, "Successful" if code == 0 else "Failed", code, detail, checks)
    warning = any(item["State"] == "Warning" for item in checks)
    assessment = "failed" if code else "warning" if warning else "passed"
    print(json.dumps(dict(code=code, job=name, assessment=assessment)))
    return code


if __name__ == "__main__":
    operation, execution, profile, *options = sys.argv[1:]
    if uuid.UUID(hex=execution).hex != execution or profile not in ("practice", "fault", "live"):
        sys.exit(10)
    if operation == "launch":
        os.environ.pop("MG_PROBE_DIR", None)
        if len(options) == 5:
            CONTEXT = json.loads(options.pop())
            if (set(CONTEXT) != {"Chain", "Trigger", "Parents", "RetryOf", "Attempt", "Schedule"}
                    or CONTEXT["Trigger"] not in ("Manual", "Scheduled", "Manual retry")
                    or type(CONTEXT["Attempt"]) is not int or not 1 <= CONTEXT["Attempt"] <= 6
                    or not isinstance(CONTEXT["Parents"], list) or len(CONTEXT["Parents"]) > 4
                    or any(v is not None and uuid.UUID(hex=v).hex != v
                           for v in (CONTEXT["RetryOf"], CONTEXT["Schedule"]))):
                sys.exit(10)
            if (profile != "live" or options[0] not in (*OPERATIONS, "backup")
                    or uuid.UUID(hex=CONTEXT["Chain"]).hex != CONTEXT["Chain"]
                    or any(uuid.UUID(hex=p).hex != p for p in CONTEXT["Parents"])):
                sys.exit(10)
        if options[0] in PROBES:
            # Keep validation events and cancellation markers in WSL memory only.
            with tempfile.TemporaryDirectory(dir="/dev/shm") as directory:
                LOGS = Path(directory)
                os.environ["MG_PROBE_DIR"] = directory
                os.environ["ANSIBLE_LOCAL_TEMP"] = str(LOGS / "local")
                os.environ["ANSIBLE_REMOTE_TEMP"] = str(LOGS / "remote")
                os.environ["PYTHONDONTWRITEBYTECODE"] = "1"
                sys.exit(launch(execution, profile, *options))
        sys.exit(launch(execution, profile, *options))
    if operation == "verify-parent":
        chain, parent, plans = options
        if profile != "live" or parent == execution or uuid.UUID(hex=parent).hex != parent:
            sys.exit(10)
        with (LOGS / (parent + ".batch.jsonl")).open(encoding="utf8") as history:
            events = [json.loads(line) for line in history]
        try:
            valid = successful_parent(events, parent, profile, chain, json.loads(plans))
        except (ValueError, KeyError, TypeError, AttributeError, IndexError):
            valid = False
        sys.exit(0 if valid else 1)
    if operation == "stage":
        if "MG_PROBE_DIR" in os.environ:
            LOGS = Path(os.environ["MG_PROBE_DIR"])
        elif options[0].startswith("probe-") and options[0][6:] not in OPERATIONS:
            sys.exit(10)
        sys.exit(stage(execution, profile, *options))
    sys.exit(10)
