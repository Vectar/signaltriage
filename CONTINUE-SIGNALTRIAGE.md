# SignalTriage continuation prompt

Paste the prompt below into a new Copilot session after opening this repository.

---

You are continuing work on the `Vectar/signaltriage` repository, a .NET 10
educational incident-assessment demo. Work in the repository root and inspect
the current files before making changes.

## Project purpose

SignalTriage evaluates synthetic incidents with an OpenAI-compatible model. It
preserves the original monitoring severity, produces an independent advisory
business severity, validates structured team/action identifiers, applies
deterministic critical-alert safety guardrails, and evaluates results with
deterministic criteria and an optional LLM judge.

Do not use real customer data. This is a demo. Prompt, context, and model
response content is intentionally captured in assessment telemetry for demo
review; production deployments must scrub or disable content-bearing telemetry.

## Current repository state

The current `main` branch is expected to contain:

- `3df6b65 Add context enhancement feedback`
- `96634f2 Add configurable hybrid rubric evaluation`
- `99ef983 Publish rubric results as custom events`

The repository is expected to be clean and synchronized with `origin/main`.
Do not rewrite history or amend existing commits.

## Important files

- `SignalTriage.Core/Models.cs`
  - Incident and assessment contracts.
  - `ContextEnhancementRequest` contains `Category`, `Question`, `Reason`,
    `Impact`, `SuggestedField`, and `SuggestedSource`.
  - `AssessmentResult` and `AssessmentRecommendation` preserve enhancement
    requests.
- `SignalTriage.Core/AssessmentService.cs`
  - Calls the assessment model.
  - Validates response contracts.
  - Supports legacy prompt contracts and v4 context-enhancement contracts.
  - Rejects generic, non-actionable, or already-supplied context requests.
  - Applies critical-alert mandatory actions.
- `SignalTriage.Core/Rubrics.cs`
  - Loads file-based rubrics and hashes their content.
  - Runs deterministic criteria.
  - Runs batched LLM-judge criteria through `IChatClient`.
  - Emits judge activity metadata and validates judge responses.
- `SignalTriage.Core/AssessmentAuditLog.cs`
  - JSONL assessment audit contract and persistence.
- `SignalTriage.Core/EnvironmentConfiguration.cs`
  - Loads persisted Windows user-scoped variables when a process environment
    does not already contain them.
- `SignalTriage.Runner/Program.cs`
  - Runs direct or API-backed experiments.
  - Supports `--rubric`, `--evaluation deterministic|hybrid`,
    `--prompt`, `--repeats`, `--smoke`, and `--output`.
  - Publishes native New Relic custom events through the Events API.
- `SignalTriage.Api/Program.cs`
  - Assessment and webhook API.
- `SignalTriage.Tests/AssessmentTests.cs`
  - Assessment, contract, guardrail, and v4 enhancement tests.
- `SignalTriage.Tests/RubricTests.cs`
  - Rubric loading, deterministic criteria, judge validation, and token tests.
- `rubrics/incident-assessment-v3.json`
  - Current rubric, including `context-gap-recognition`.
- `prompts/baseline-v4.json`
- `prompts/improved-v4.json`
  - Version 4 assessment contracts with `contextEnhancementRequests`.
- `Set-SignalTriageEnvironment.ps1`
  - Persists AI/New Relic configuration as Windows user variables and installs
    a PowerShell profile loader.

## Environment configuration

The setup script stores values as Windows user-scoped variables:

- `Ai__Endpoint`
- `Ai__ApiKey`
- `Ai__Model`
- `Judge__Endpoint`
- `Judge__ApiKey`
- `Judge__Model`
- `NewRelic__ApiKey`
- `NewRelic__Region`
- `NewRelic__AccountId`
- `OTEL_SERVICE_NAME`
- OTLP endpoint/header/protocol/exporter variables

Never print or commit secret values. If an old terminal does not have the
variables, restart it or run:

```powershell
. $PROFILE.CurrentUserAllHosts
```

The API and runner also load persisted user variables automatically on Windows.

## Offline validation

Use the smallest relevant commands first:

```powershell
dotnet build SignalTriage.slnx --no-restore
dotnet test SignalTriage.Tests\SignalTriage.Tests.csproj --no-restore
git diff --check
```

The known existing warning is `NU1903` for transitive
`Microsoft.OpenApi 2.0.0`. Do not broaden scope to fix it unless explicitly
requested.

If a running API locks `SignalTriage.Core.dll`, stop only the specific API PID
before rebuilding. Do not use name-based process termination.

## Demo commands

Deterministic evaluation:

```powershell
dotnet run --project SignalTriage.Runner -- `
  --prompt improved-v4 `
  --rubric incident-assessment-v3 `
  --evaluation deterministic `
  --smoke `
  --repeats 1 `
  --output results/deterministic-smoke.json
```

Hybrid evaluation:

```powershell
dotnet run --project SignalTriage.Runner -- `
  --prompt improved-v4 `
  --rubric incident-assessment-v3 `
  --evaluation hybrid `
  --smoke `
  --repeats 1 `
  --output results/hybrid-smoke.json
```

The runner requires AI configuration and New Relic account/key configuration
because it publishes custom events. Results under `results/` are ignored by
Git and should not be committed.

## New Relic event types

The native Events API publishes:

- `llmrubrictest`: one assessment-level event per attempted assessment.
- `llmrubriccriterion`: one event per criterion evaluation.
- `llmcontextenhancement`: one event per context enhancement request.

Useful NRQL:

```sql
FROM llmcontextenhancement
SELECT count(*)
FACET suggestedField
SINCE 30 minutes ago
```

```sql
FROM llmrubriccriterion
SELECT percentage(count(*), WHERE passed = true)
FACET criterionId, evaluationMethod
SINCE 30 minutes ago
```

```sql
FROM llmrubrictest
SELECT *
SINCE 30 minutes ago
```

Telemetry publication failures are reported separately in the runner output as
`telemetryPublishFailures`; do not classify them as assessment failures.

## Latest context-feedback validation

An isolated, disposable six-scenario experiment was run with:

- prompt: `improved-v4`
- rubric: `incident-assessment-v3`
- mode: `hybrid`
- six context variants
- three repeats per variant
- 18 assessments and 18 judge calls

Result file:

`results/context-feedback-hybrid.json`

Observed result:

- 18/18 assessments scored
- 0 invalid responses
- 0 infrastructure failures
- 0 telemetry publication failures
- 15/18 advisory severity correct
- 18/18 team routing correct
- 18/18 action routing correct
- deterministic criterion pass rate: 97.2%
- judge criterion pass rate: 100%
- 57 context enhancement requests

The model produced useful actionable requests, but it did not always request the
exact deliberately missing field. In particular:

- Missing environment sometimes produced impact or alert-state requests instead
  of consistently asking for production/staging/development.
- Conflicting context did not always explicitly identify the conflict.
- Enriched context avoided the supplied environment/ownership/dependency facts,
  but still requested unresolved alert-state, impact-scope, and deployment
  causality evidence.

Treat these as validation findings, not as reasons to silently alter scoring.

## Recommended next work

1. Inspect the current v4 validation behavior and decide whether the prompt
   should be refined to prioritize the explicitly missing category.
2. Add deterministic tests for:
   - valid request deserialization and all required fields;
   - valid category/impact conventions if the contract is tightened;
   - one custom event per request and no duplicate publishing;
   - correlation of assessment ID, run ID, case ID, prompt hash, and context
     hash.
3. Consider adding explicit `Impact` enum values or a stable impact taxonomy
   only if the product requirement calls for aggregation by impact. Preserve
   backward compatibility.
4. If changing prompt/rubric behavior, run small paired experiments only.
   Do not run large experiments automatically.
5. Update README documentation for any changed commands or event attributes.
6. Run build/tests and inspect `git diff --check` before committing.

## Operating constraints

- Make surgical changes and preserve existing behavior.
- Do not modify the existing baseline incident fixtures or existing v1-v3
  prompts unless explicitly requested.
- Do not add databases, UI applications, deployment infrastructure, or
  unrelated dependency upgrades.
- Do not fabricate live results.
- Do not commit generated result files or secrets.
- Do not commit or push unless the user explicitly asks.
- When committing, omit the Copilot co-author trailer unless the user asks for
  it.

Start by checking `git status`, reading the relevant files, and confirming the
current branch before acting.
