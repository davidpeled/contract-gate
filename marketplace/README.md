# Contract Gate marketplace

AI assistant extensions that configure Contract Gate in other repositories.

## Claude Code

The marketplace manifest is at the repository root (`.claude-plugin/marketplace.json`) so it can be
added by repository name:

```
/plugin marketplace add davidpeled/contract-gate
/plugin install contract-gate@contract-gate
```

Local checkout: `/plugin marketplace add ./path/to/contract-gate`.

Plugin contents (`claude/plugins/contract-gate`):

| Kind | Name | Purpose |
| --- | --- | --- |
| Skill | `setup-api-gate` | Detect the stack, add `contract-gate.json` and the API gate workflow |
| Skill | `setup-event-gate` | Registry layout, code-first consumer manifests, event gate workflow |
| Skill | `triage-contract-gate` | Explain a failing report and pick a compatible fix |
| Skill | `add-schema-adapter` | For contributors: add a framework or schema-language adapter |
| Agent | `contract-gate-configurator` | End-to-end setup in the current repository |
| Command | `/contract-gate-init [api\|events\|both]` | Runs the agent |

Validate with `claude plugin validate .` and `claude plugin validate marketplace/claude/plugins/contract-gate`.

## GitHub Copilot

`copilot/.github` mirrors the layout Copilot reads from a repository:

| Path | Used by |
| --- | --- |
| `.github/agents/contract-gate-configurator.agent.md` | Copilot custom agent (coding agent, VS Code, CLI) |
| `.github/instructions/contract-gate.instructions.md` | Path-scoped instructions for contracts and event schemas |
| `.github/prompts/contract-gate-init.prompt.md` | Prompt file (`/contract-gate-init` in VS Code chat) |
| `.github/skills/*/SKILL.md` | Agent skills (same files as the Claude plugin) |

Install into a repository:

```bash
marketplace/copilot/install.sh /path/to/your/repo
```

The Copilot skills are generated from the Claude plugin skills: edit the Claude copy, then run
`node tools/sync-marketplace.mjs`.
