# SignalTriage

SignalTriage is a small, locally runnable educational demo for assessing synthetic
incidents with an AI model. It demonstrates how prompt versions, structured output
validation, explicit evidence/uncertainty, and safety guardrails can make a
probabilistic recommendation measurable. It is advisory only: the original alert
severity is always preserved and critical alerts are never automatically downgraded.

## Run offline

Requires the .NET 10 SDK. No credentials or external calls are needed to build and
run the deterministic tests:

```powershell
dotnet restore
dotnet build SignalTriage.slnx
dotnet test SignalTriage.Tests\SignalTriage.Tests.csproj
```

## Run the API

An AI-compatible endpoint is opt-in. The interactive setup script asks for the
endpoint, model, AI key, New Relic region, New Relic account ID, and New Relic
key the first time. It saves them as Windows user-scoped environment variables,
so subsequent terminals and runs reuse them:

```powershell
.\Set-SignalTriageEnvironment.ps1
dotnet run --project SignalTriage.Api
```

Use parameters to change non-secret values later:

```powershell
.\Set-SignalTriageEnvironment.ps1 `
  -AiEndpoint "https://api.openai.com/v1" `
  -AiModel "gpt-6-luna" `
  -NewRelicRegion "US" `
  -NewRelicAccountId "8507331" `
  -NewRelicServiceName "signaltriage-demo"
```

The script maps US to `https://otlp.nr-data.net` and EU to
`https://otlp.eu01.nr-data.net`, and sets `OTEL_EXPORTER_OTLP_HEADERS` to the
New Relic `api-key` header. The API registers an OpenTelemetry OTLP exporter and emits assessment spans and
metrics when these variables are present. Verify delivery in New Relic rather
than assuming that a configured exporter has been received.

The keys are stored in the Windows user environment under `Ai__ApiKey` and
`NewRelic__ApiKey`; the account ID is stored under `NewRelic__AccountId`. The
script does not print secrets after entry. The prompt accepts pasted values in
the VS Code terminal. Remove the keys when no longer needed with:

```powershell
[Environment]::SetEnvironmentVariable("Ai__ApiKey", $null, "User")
[Environment]::SetEnvironmentVariable("NewRelic__ApiKey", $null, "User")
```

The endpoint and model are configurable because providers differ. With credentials,
submit a synthetic incident:

For this demo, the setup script defaults to the OpenAI-compatible endpoint
`https://api.openai.com/v1` and the hand-coded model name `gpt-6-luna`. Without
an API key or a reachable model endpoint, the offline build and tests still work,
but the API correctly returns HTTP 503 because no assessor is configured. You can
override the demo defaults when needed:

```powershell
.\Set-SignalTriageEnvironment.ps1 `
  -AiEndpoint "http://localhost:11434/v1" `
  -AiModel "llama3.2"
```

```powershell
$body = @{
  id = "checkout-timeouts-01"
  alertSeverity = "High"
  service = "checkout"
  error = "gateway timeout from payment dependency"
  historyAndResolutions = @("Usually caused by payment provider saturation")
  recentDeployments = @("checkout 2026.11.28.1")
  dependencies = @("payments", "fraud")
  businessCustomerImpact = "Some customers cannot complete checkout"
} | ConvertTo-Json
Invoke-RestMethod http://localhost:5000/incidents/assess -Method Post `
  -ContentType "application/json" -Body $body
```

Use `?prompt=baseline-v1`, `?prompt=improved-v1`, `?prompt=baseline-v2`,
`?prompt=improved-v2`, `?prompt=baseline-v3`, or `?prompt=improved-v3` to
compare immutable prompt versions. The v2/v3 prompts use stable owning-team
and recommended-action identifiers. V3 explicitly separates original monitoring
severity, advisory business severity, and mandatory operational actions. Every
result includes the prompt ID and SHA-256 content hash. The raw
model recommendation is retained separately from the final recommendation so a
guardrail cannot mask an unsafe output. A missing key returns HTTP 503; malformed
model JSON returns HTTP 422.

## Provider-agnostic alert webhooks

Monitoring systems detect problems; SignalTriage interprets their significance.
The webhook boundary normalizes provider-native payloads before enrichment or AI
assessment:

```text
POST /webhooks/newrelic
POST /webhooks/generic
```

New Relic payload example:

```powershell
$payload = Get-Content .\fixtures\provider\newrelic-alert-1.json -Raw
Invoke-RestMethod http://localhost:5000/webhooks/newrelic -Method Post `
  -ContentType "application/json" -Body $payload
```

Generic normalized alert example:

```powershell
$payload = @{
  externalAlertId = "generic-demo-01"
  sourceProvider = "generic"
  title = "Queue depth"
  severity = "High"
  affectedService = "fulfillment"
  description = "Queue is growing"
} | ConvertTo-Json
Invoke-RestMethod http://localhost:5000/webhooks/generic -Method Post `
  -ContentType "application/json" -Body $payload
```

Unsupported providers return HTTP 404. Invalid JSON returns HTTP 400, and
unknown or missing severity values return HTTP 422. Provider-native payloads can be written to the local ignored
`results/webhook-audit.jsonl` only when content capture is enabled; raw provider
metadata is not sent to the model. Enrichment is loaded from
`fixtures/provider/alert-context.json` and operates on the normalized alert.
Service-level context can be supplemented by incident-specific entries keyed
by provider and external alert ID. The response contains the normalized alert,
enriched incident context, and the existing AI assessment. The v2/v3 assessment
input includes sanitized alert title, state, conditions, entities, services,
ownership, dependencies, and business impact, plus the synthetic decision
catalog; it never includes the raw webhook payload or evaluation expectations.

## Reviewable assessment log

Each successful API assessment appends three JSONL records to
`results/assessment-audit.jsonl` (failures are also recorded):

1. `assessment.started` — incident input, prompt ID, and prompt hash.
2. `model.response` — incident input and the raw model output.
3. `assessment.completed` — raw recommendation, final recommendation after
   guardrails, guardrail status, and latency in milliseconds.

Review a run from PowerShell:

```powershell
Get-Content .\results\assessment-audit.jsonl |
  ForEach-Object { $_ | ConvertFrom-Json } |
  Where-Object incidentId -eq "checkout-timeouts-01" |
  Format-List
```

The audit log is local-only, machine-readable, and ignored by Git. Incident and
model content in these records is disabled by default; the event metadata remains.
Opting in to content capture also enables raw webhook payloads in the webhook
audit log. Do not put production secrets or sensitive customer data in incident
fixtures.

The lightweight OpenAPI document is available at
`http://localhost:5000/openapi/v1.json`. The port may differ when the SDK selects
another launch profile.

## Evaluation design

The tests use a fake `IChatClient`, so safety and invalid-output behavior are
repeatable and offline. The independent rubric in
`SignalTriage.Core/Evaluation.cs` measures advisory severity, owning-team
routing, recommended-action routing, critical under-triage, invalid responses,
and ambiguity counts with explicit denominators. Raw model and guardrail-final
recommendations are scored independently. Ten synthetic cases are in
`fixtures/synthetic-incidents.json`; expected outcomes are not sent to the
assessment model. Do not fabricate live results.

The API configures OpenTelemetry traces and metrics through the standard OTLP
exporter. The setup script provides `OTEL_EXPORTER_OTLP_ENDPOINT`,
`OTEL_EXPORTER_OTLP_HEADERS`, and related variables for New Relic. The custom
metrics are `signaltriage.assessments.total` with an `outcome` dimension and
`signaltriage.assessment.duration` in milliseconds. Assessment spans use the
`SignalTriage.Assessment` source and include provider, external alert ID,
normalization/enrichment outcomes, incident ID, prompt ID, original severity,
and guardrail status. The direct Runner also exports this source, with assessment
and judge spans nested under the experiment span. The assessment span's
`signaltriage.assessment_model_call_latency_ms` measures the chat client call;
`signaltriage.assessment_latency_ms` measures the existing assessment service
stopwatch, including the call, validation, and guardrails.
`signaltriage.assessment_processing_latency_ms` is the same service stopwatch
less the model-call time, including audit and validation work. The judge's
`signaltriage.judge_latency_ms` includes judge setup and its model call, but not
response validation. These are not the parent experiment span's duration.

Prompt text, serialized incident context, and raw model response on spans are
disabled by default. To enable them **only for synthetic data**, set
`SignalTriage__CaptureContent=true` in the API and/or Runner process environment
before startup. The same opt-in controls content in assessment and webhook
audits and content-bearing criterion and context-enhancement events. Disabling
it does not remove identifiers or other metadata that may itself be sensitive.
Raw experiment result JSON intentionally still contains decisions and evaluation
details regardless of this setting; protect those local artifacts separately.
Existing logs and previously exported telemetry are not changed. Do not send
real customer data through this demo. Run the app with the configured variables, make an
assessment, and verify the OTLP data in the selected New Relic account before
claiming telemetry arrived.

## Independent batch runner

The explicit experiment manifest at
`fixtures/experiments/newrelic-demo-manifest.json` associates each evaluation
case with one provider, one payload file, one enrichment context, and one
expected outcome. It rejects missing cases, missing enrichment, unsupported
providers, and context/configuration files used as webhook payloads before any
AI request. The console runner makes no calls unless both `Ai__Endpoint` and
`Ai__ApiKey` are present, defaults to 30 passes, and writes a machine-readable
report under the ignored `results` directory:

```powershell
$env:Ai__Endpoint = "https://api.openai.com/v1"
$env:Ai__Model = "gpt-6-luna"
dotnet run --project SignalTriage.Runner -- --prompt baseline-v3 --repeats 30
dotnet run --project SignalTriage.Runner -- --prompt improved-v3 --repeats 30
```

Use `--fixtures`, `--repeats`, and `--output` to override defaults. To exercise
the end-to-end webhook path against a locally running API, use a small smoke
run:

```powershell
dotnet run --project SignalTriage.Runner -- --api http://localhost:5000 --smoke --repeats 1
```

Reports include dataset/rubric hashes, run/case identifiers, prompt hashes,
actual response model IDs, raw and final decisions, independent advisory
severity/team/safety scores, criterion results, denominators, latency, and
per-request failures without aborting the whole run. Evaluation spans are
exported through the existing OTLP configuration and correlate run ID,
assessment ID, iteration, prompt, model, and rubric without exporting payloads.
When the provider reports usage, reports include token observations; otherwise
usage remains null. Live runs are explicit and are never part of build or test
commands.

Rubrics are loaded from `rubrics/` and can be selected without recompiling:

```powershell
dotnet run --project SignalTriage.Runner -- `
  --prompt baseline-v3 `
  --rubric incident-assessment-v3 `
  --evaluation deterministic `
  --repeats 1
```

Use `--evaluation hybrid` to run the semantic criteria through the independently
configured judge gateway. `Judge__Endpoint`, `Judge__ApiKey`, and
`Judge__Model` are supported; each falls back to the corresponding `Ai__`
setting when absent. A hybrid smoke run is:

```powershell
dotnet run --project SignalTriage.Runner -- `
  --prompt baseline-v3 `
  --rubric incident-assessment-v3 `
  --evaluation hybrid `
  --smoke `
  --repeats 1
```

Each rubric evaluation is published as a New Relic custom event with
`eventType=llmrubrictest` through the New Relic Events API. The event includes
the evaluation span trace ID, span ID, assessment ID, run/iteration, model and
prompt identifiers, raw/final severity and action scores, critical
under-triage, operational safety, and guardrail intervention count. It does
not include alert payloads or model content. Query it with:

```sql
FROM llmrubrictest
SELECT *
SINCE 30 minutes ago
```

The runner requires `NewRelic__AccountId` and `NewRelic__ApiKey`. The setup
script persists the account ID as a user variable. Evaluation traces continue
to use OTLP; rubric events use the Events API so `eventType` becomes the
custom event type rather than a field on a generic `Log` record.

Each criterion evaluation is also published as `llmrubriccriterion`, including
its expected and actual values, score, threshold, status, explanation,
evaluation method and target, rubric hashes, correlation IDs, and judge
metadata when applicable. Judge latency and token usage are recorded once on
the `SignalTriage.Judge` span for a batch; criterion events share its
`judgeEvaluationId` and do not duplicate usage.

Example queries:

```sql
FROM llmrubriccriterion
SELECT percentage(count(*), WHERE passed = true)
FACET criterionId
SINCE 30 minutes ago
```

Prompt contracts `baseline-v4` and `improved-v4` add the advisory
`contextEnhancementRequests` collection. Each request identifies a stable
category, a specific missing-information question, its decision impact, and a
suggested field/source. An empty collection is valid; requests are advisory
only and do not trigger external lookups or policy changes.

When a v4 assessment returns requests, the runner publishes one native
`llmcontextenhancement` event per request with assessment and experiment
correlation, prompt/context hashes, category, question, reason, impact, field,
source, and model ID. Example queries:

```sql
FROM llmcontextenhancement
SELECT count(*)
FACET category, suggestedField
SINCE 7 days ago
```

```sql
FROM llmcontextenhancement
SELECT count(*)
FACET question, suggestedSource
SINCE 7 days ago
LIMIT 100
```

```sql
FROM llmrubriccriterion
SELECT percentage(count(*), WHERE passed = true)
FACET promptId, criterionId, evaluationMethod
SINCE 30 minutes ago
```

```sql
FROM llmrubriccriterion
SELECT *
WHERE evaluationStatus IN ('evaluator_failure', 'not_evaluated')
SINCE 30 minutes ago
```
