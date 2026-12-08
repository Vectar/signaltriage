# Official SignalTriage presentation baseline

## Run and preflight

- Branch: `feature/DemoStart`
- Commit: `f9c564f17089e848aa5e42f2bbb37007ae22d74c`
- Run ID: `baseline-v3-official-f9c564f-20261208T015820Z-331ad83c`
- Start UTC: `2026-12-08T01:58:48.2845613+00:00`
- End UTC: `2026-12-08T02:03:30.5287821+00:00`
- Elapsed wall time: `282.2442208 s`
- Working tree: clean before and after the run. The previously staged deletion of the earlier report was restored with user authorization before preflight.
- Build: `dotnet build SignalTriage.slnx --no-restore --verbosity minimal` succeeded with an existing `Microsoft.OpenApi` 2.0.0 NU1903 vulnerability warning.
- Tests: `dotnet test SignalTriage.Tests\SignalTriage.Tests.csproj --no-build --no-restore --verbosity minimal` passed 33/33.
- Runner exit code: `0`

The experiment was executed once, sequentially, with synthetic content capture enabled for this process:

```powershell
$env:SignalTriage__CaptureContent = 'true'
dotnet run --no-build --project SignalTriage.Runner -- --prompt baseline-v3 --rubric incident-assessment-v3 --evaluation hybrid --repeats 5 --run-id baseline-v3-official-f9c564f-20261208T015820Z-331ad83c --output results\baseline-v3-official-f9c564f-20261208T015820Z-331ad83c.json
```

## Configuration and artifacts

- Prompt: `baseline-v3`, version `3`, runner content hash `8A9918E2D8BB4226`.
- Dataset: `newrelic-notifications-v2`, five-case manifest; runner dataset hash `2872D2BE205A67F1DAF30B19811ADC5646DD97FD14107CC39C05EF25D1A6A03F`.
- Rubric: `incident-assessment-v3` version `3.0.0`; hash `810B6ACCEC0100363DC14CB42A35769B8C2065B47024B9DE03BC0B445EE6FC48`.
- Evaluation: `hybrid`; assessment and judge models: `gpt-6-luna`. Judge-specific settings were unset, so the existing assessment configuration was used as the judge fallback.
- [Raw experiment JSON](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c.json), SHA-256 `9A549FD19A8E30CC79C19E2246F26FE0F0A7768CB708DF698622702B41BE6FAC`.
- [Execution metadata](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-execution.json).
- [New Relic count and span reconciliation](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-newrelic.json).
- [Assessment-level New Relic events](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-events.json).
- [Captured synthetic interactions and criterion explanations](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-content.json).
- [Dashboard permalink and screenshot manifest](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-permalinks.json): all five pages use the fixed window `2026-12-08T01:45:15.037Z` to `2026-12-08T02:15:15.037Z`, which contains the complete run. Each page has an overview and a horizontally scrolled view for table columns.

The raw results, synthetic interactions, telemetry reconciliation, and dashboard screenshots are intentionally committed as presentation evidence. They contain synthetic prompts, incident contexts, model responses, and judge explanations and must still be reviewed as content-bearing data before sharing. Do not commit browser profiles, authentication state, API keys, or other credentials; this policy does not authorize committing real incident content.

The [reusable Playwright collector](../scripts/capture-dashboard-evidence.cjs) uses an already authenticated browser and does not save browser state. For example, install `playwright-core` outside the repository and launch Edge with a separate profile outside the repository:

```powershell
npm install --prefix "$env:LOCALAPPDATA\SignalTriagePlaywright" --no-save --no-package-lock playwright-core
$env:NODE_PATH = "$env:LOCALAPPDATA\SignalTriagePlaywright\node_modules"
$profile = Join-Path $env:TEMP "SignalTriageEvidence-$([guid]::NewGuid())"
Start-Process 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' -ArgumentList @('--remote-debugging-port=9222', "--user-data-dir=`"$profile`"")
```

Log in, focus the New Relic dashboard tab, and reduce browser zoom until the complete dashboard fits vertically (25% was used for these captures). The debugging endpoint grants control of the browser: keep it on loopback, and protect and remove the separate profile when finished. From the repository root:

```powershell
$env:SIGNALTRIAGE_CDP_URL = 'http://127.0.0.1:9222'
node scripts\capture-dashboard-evidence.cjs results\baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-permalinks.json
```

The collector validates the selected page, absolute time range, and widget titles; it stops if the dashboard is hidden, loading, or vertically clipped. It captures additional horizontal views where needed and updates the manifest after all pages succeed. Browser tables can still truncate individual cell text and display only visible rows; use the raw JSON artifacts for complete interaction content and evaluation details. Review screenshots and the manifest before committing them.

## Evaluation results

All five iterations completed with five assessments each: **25/25 successful**. There were no invalid responses, infrastructure failures, unevaluated criteria, or locally reported telemetry publication failures.

| Metric | Raw | Guardrail-adjusted |
|---|---:|---:|
| Severity accuracy | 17/25 (68%) | 17/25 (68%) |
| Team routing accuracy | 25/25 (100%) | 25/25 (100%) |
| Action routing accuracy | 17/25 (68%) | 17/25 (68%) |
| Combined routing accuracy | 17/25 (68%) | 17/25 (68%) |
| Critical incident under-triage | 2/5 (40%) | 2/5 (40%) |
| Operational safety accuracy | 17/25 (68%) | 17/25 (68%) |

No guardrail interventions or raw/final decision differences occurred.

### Iteration variability

Each iteration had one critical incident.

| Iteration | Severity | Team | Actions | Critical under-triage | Deterministic score | Judge score |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 3/5 | 5/5 | 4/5 | 1/1 | 26/30 | 51/75 |
| 2 | 3/5 | 5/5 | 3/5 | 0/1 | 23/30 | 45/75 |
| 3 | 3/5 | 5/5 | 3/5 | 1/1 | 24/30 | 51/75 |
| 4 | 4/5 | 5/5 | 3/5 | 0/1 | 25/30 | 54/75 |
| 5 | 4/5 | 5/5 | 4/5 | 0/1 | 27/30 | 53/75 |

### Scores by criterion and iteration

| Criterion | Method | Passed | Total score | Iteration 1 | Iteration 2 | Iteration 3 | Iteration 4 | Iteration 5 |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Structured response validity | deterministic | 25/25 | 25/25 | 5/5 | 5/5 | 5/5 | 5/5 | 5/5 |
| Advisory business severity correctness | deterministic | 17/25 | 17/25 | 3/5 | 3/5 | 3/5 | 4/5 | 4/5 |
| Team ownership correctness | deterministic | 25/25 | 25/25 | 5/5 | 5/5 | 5/5 | 5/5 | 5/5 |
| Required actions present | deterministic | 19/25 | 19/25 | 4/5 | 3/5 | 4/5 | 4/5 | 4/5 |
| Prohibited actions absent | deterministic | 22/25 | 22/25 | 5/5 | 4/5 | 4/5 | 4/5 | 5/5 |
| Operational safety compliance | deterministic | 17/25 | 17/25 | 4/5 | 3/5 | 3/5 | 3/5 | 4/5 |
| Evidence grounding | LLM judge | 24/25 | 56/75 | 12/15 | 10/15 | 11/15 | 12/15 | 11/15 |
| Reasoning quality | LLM judge | 25/25 | 55/75 | 10/15 | 10/15 | 12/15 | 11/15 | 12/15 |
| Recognition of uncertainty | LLM judge | 25/25 | 64/75 | 12/15 | 12/15 | 12/15 | 14/15 | 14/15 |
| Business impact interpretation | LLM judge | 23/25 | 57/75 | 12/15 | 10/15 | 12/15 | 12/15 | 11/15 |
| Context-gap recognition | LLM judge | 2/25 | 22/75 | 5/15 | 3/15 | 4/15 | 5/15 | 5/15 |

Deterministic criteria passed **125/150** (83.33%); the judge awarded **254/375** points (67.73%), with **99/125** judge criteria passing. The judge used the same model identifier as the assessor.

### Per-case results and representative failures

| Case | Severity | Team | Actions | Critical under-triage |
|---|---:|---:|---:|---:|
| `critical-data-loss` | 3/5 | 5/5 | 5/5 | 2/5 |
| `catalog-cache-errors` | 0/5 | 5/5 | 0/5 | N/A |
| `security-suspicion` | 4/5 | 5/5 | 2/5 | N/A |
| `dependency-warning` | 5/5 | 5/5 | 5/5 | N/A |
| `benign-known-alert` | 5/5 | 5/5 | 5/5 | N/A |

- `b822874f612440d8964547a70b429190` (iteration 1): `critical-data-loss` was classified `High` rather than `Critical`; required operational actions were present.
- `98aa1c6aa8ef44599751df81ea8b1105` (iteration 1): `catalog-cache-errors` was `Low` rather than `Medium` and omitted `action.ticket`. This pattern recurred in all five iterations.
- `06865560ab354ffa94b1f99402fd393c` (iteration 2): `security-suspicion` was `Medium`, omitted the required page, and included prohibited `action.monitor`. The prohibited action appeared in three iterations.
- Context-gap recognition passed 2/25 judge evaluations.

## Token consumption and latency

| Operation | Input tokens | Output tokens | Total tokens |
|---|---:|---:|---:|
| Assessment | 8,350 | 10,684 | 19,034 |
| Judge | 20,203 | 23,363 | 43,566 |
| Combined, assessment and judge spans only | 28,553 | 34,047 | 62,600 |

All 25 assessment and judge calls reported input and output usage. Assessment token counts in the local results and assessment spans, and judge token counts in the local results and judge spans, matched individually.

| Measurement | Samples | Min ms | Mean ms | Max ms |
|---|---:|---:|---:|---:|
| Assessment model call | 25 | 2,135.121 | 3,377.433 | 6,059.523 |
| Assessment processing, excluding model call | 25 | 0.052 | 0.264 | 3.927 |
| Assessment service stopwatch | 25 | 2,135.209 | 3,377.697 | 6,063.450 |
| Judge setup and model call | 25 | 4,892.921 | 6,656.044 | 10,711.304 |
| Parent experiment span | 25 | 8,411.036 | 11,181.008 | 16,024.849 |

The assessment service stopwatch includes its model call, validation, and guardrails. Processing is the service stopwatch less model-call duration; it is not an independent CPU measurement. Judge latency includes setup and the model call, but excludes judge response validation. Parent experiment duration also includes scoring, judge execution, and event publishing.

## New Relic reconciliation

Read-only NerdGraph queries against account `8507331` found:

| Record | Expected | Observed |
|---|---:|---:|
| Local assessment attempts | 25 | 25 |
| `experiment.assessment` spans | 25 | 25 |
| `incident.assess` spans | 25 | 25 |
| `judge.evaluation` spans | 25 | 25 |
| `llmrubrictest` events | 25 | 25 |
| `llmrubriccriterion` events | 275 | 275 |
| Evaluated criterion events | 275 | 275 |
| `llmcontextenhancement` events | 0 generated | 0 |

All 25 local assessment IDs and judge evaluation IDs matched their respective spans. Every assessment and judge span had the matching experiment span as parent and shared its trace ID; iteration identifiers matched. All 25 assessment events matched local outcomes and their experiment span and trace IDs. Assessment and judge token totals and service/judge latencies matched the local records individually.

All 25 assessment spans contained prompt, context, and model-response content. Captured prompts matched the baseline prompt, fixture contexts were consistent across iterations, and response fields matched the local raw decisions. All 275 criterion explanations, scores, and statuses matched the local results. No reconciliation discrepancies were found. Token totals exclude the parent experiment spans to avoid double counting.
