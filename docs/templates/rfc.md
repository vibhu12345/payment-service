# RFC NNNN: <title>

- Status: Proposed
- Author: <name>
- Date: <yyyy-mm-dd>

## The problem

<Two or three sentences: who needs what, and why now.>

## Functional requirements

| FR | Requirement |
|---|---|
| FR1 | <One thing the system must do. Start with a verb.> |
| FR2 | |

## Assumptions and open questions

- <Anything you assumed because the requirement did not say. Mark each one "Assumed" or "Open".>

## A first solution

<The simplest code that meets every FR, with `// FRn` comments. Keep it short.>

## What can fail

Check each row against the first solution. Delete rows that cannot happen; add rows that are specific to this change.

| Scenario | What happens with the first solution | Breaks |
|---|---|---|
| The client times out and retries | | |
| Two copies of the same request arrive at once | | |
| The process restarts in the middle | | |
| The save succeeds but the event is lost, or the other way round | | |
| A dependency is slow or down | | |
| The caller sends a value it should not control (price, fee, role) | | |
| Input is missing, too large or malformed | | |
| Someone without permission calls it | | |
| Something fails in production and nobody can tell why | | |

## Non-functional requirements

| NFR | What it means here | Met by |
|---|---|---|
| Idempotency and consistency | | ADR NNNN |
| Correctness | | |
| Security | | |
| Reliability | | |
| Performance and scalability | | |
| Observability | | |
| Maintainability and testability | | |

## Design

- C4 diagrams: `docs/architecture/c4.md` (update levels 1 and 2 if a caller, a store or a dependency changes)
- Threat model: `docs/architecture/threat-model.md` (add a row for each new trust boundary)
- Decisions: <links to the ADRs>

## Out of scope

- <What this change does not do, and why.>
