# Local Ansible practice

Use Ubuntu in WSL with Python 3, Git and Ansible Core. If WSL is missing,
run `wsl --install -d Ubuntu` in administrator PowerShell, restart if prompted
and complete Ubuntu setup. In Ubuntu, install the tools with

```bash
sudo apt update
sudo apt install python3 git ansible-core
```

From Ubuntu, adjust the checkout path if needed. Set the config explicitly
because Ansible can skip automatic config discovery on writable Windows
mounts. Use a trusted checkout.

```bash
cd /mnt/c/Users/ravne/Desktop/MomentumGroves/Automation/Ansible
export ANSIBLE_CONFIG="$PWD/ansible.cfg"
ansible-inventory --graph
ansible-playbook Playbooks/validate.yml
ansible-playbook Playbooks/prepare.yml --check
ansible-playbook Playbooks/prepare.yml
ansible-playbook Playbooks/prepare.yml
```

The inventory graph should show `localhost` under `local`. Tasks run in WSL
without SSH. Both plays explicitly load `GroupVars/local.yml` via `vars_files`.
Automatic discovery looks for `group_vars/` beside the inventory or playbook.

Validation checks Git and the listed project directories. A missing .NET 10
SDK in WSL produces an informational message. If detected, that message task
is skipped. Expect `changed=0` and `failed=0` on success.

`--check` previews changes. The first actual run creates ignored directories
`practice/logs/`, `practice/reports/` and `practice/job-outputs/`. The recap
counts the loop as one changed task. Run it again and expect `changed=0`
because the directories already exist. This is idempotency.
