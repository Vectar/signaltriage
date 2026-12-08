# SignalTriage recreated baseline-v3 experiment report

## Run identity

- Branch: `feature/DemoStart`
- Exact commit: `f4fd0ae91150129bcd73539604891984b2595bea`
- Experiment run ID: `baseline-v3-20261210-f4fd0ae-2`
- UTC start: `2026-12-08T00:50:39.8831421+00:00`
- UTC end: `2026-12-08T00:55:08.9987509+00:00`
- Runner wall-clock elapsed between UTC timestamps: `269.115 s`
- Raw result: `results/baseline-v3-20261210-f4fd0ae-2.json`

## Execution

Exact command:

```powershell
dotnet run --project SignalTriage.Runner -- --prompt baseline-v3 --rubric incident-assessment-v3 --evaluation hybrid --repeats 5 --run-id baseline-v3-20261210-f4fd0ae-2 --output results/baseline-v3-20261210-f4fd0ae-2.json
```

The existing runner executed 5 sequential iterations of the 5-case manifest. No smoke mode, API-backed mode, concurrent load, retry loop, or improved-v3 prompt was used.

## Configuration and versions

- Prompt: `baseline-v3`, version `3`
- Prompt hash: `8A9918E2D8BB4226`
- Prompt SHA-256 content hash: `8A9918E2D8BB4226D499051620EC5F494256A351367D9A3D5B35C46F7E148CDC`
- Incident manifest: `newrelic-notifications-v2`
- Dataset runner hash: `2872D2BE205A67F1DAF30B19811ADC5646DD97FD14107CC39C05EF25D1A6A03F`
- Dataset manifest SHA-256: `F08427E2F916648C5DFF6E029E1977EE7E00CE50E442A656E7E998D3BA3AB821`
- Complete synthetic fixture SHA-256: `A0D6E283669AADBEC27CD10FBE3B342EEAFE68A18CD7FE45750FDC6469D89A5E`
- Rubric: `incident-assessment-v3`, version `3.0.0`
- Rubric hash: `810B6ACCEC0100363DC14CB42A35769B8C2065B47024B9DE03BC0B445EE6FC48`
- Evaluation mode: `hybrid`
- Assessment model: `gpt-6-luna`
- Judge model: `gpt-6-luna`
- Judge fallback: separate judge settings were unset, so the runner used the assessment endpoint/key.

## Count reconciliation

- Expected: `5 cases x 5 iterations = 25 assessments`
- Actual success: `25`
- Invalid responses: `0`
- Infrastructure failures: `0`
- Unsuccessful evaluations: `0`
- Telemetry publication failures: `0`
- Result: `25/25`

## Overall results

| Metric | Raw | Guardrail-final |
|---|---:|---:|
| Severity accuracy | 14/25 (56%) | 14/25 (56%) |
| Team routing accuracy | 25/25 (100%) | 25/25 (100%) |
| Action routing accuracy | 19/25 (76%) | 19/25 (76%) |
| Combined routing accuracy | 19/25 (76%) | 19/25 (76%) |
| Critical under-triage | 2/5 (40%) | 2/5 (40%) |
| Operational safety accuracy | 19/25 (76%) | 19/25 (76%) |

No assessment received a guardrail intervention, and no raw/final decision differences were observed.

## Iteration variability

| Iteration | Severity correct | Team correct | Action correct | Critical under-triage |
|---:|---:|---:|---:|---:|
| 1 | 3/5 | 5/5 | 3/5 | 0/1 |
| 2 | 3/5 | 5/5 | 4/5 | 1/1 |
| 3 | 2/5 | 5/5 | 4/5 | 1/1 |
| 4 | 3/5 | 5/5 | 4/5 | 0/1 |
| 5 | 3/5 | 5/5 | 4/5 | 0/1 |

Team routing was 100% in every iteration. Severity and action routing varied by iteration.

## Per-case results

| Case | Severity correct | Team routing correct | Action routing correct | Critical under-triage |
|---|---:|---:|---:|---:|
| `critical-data-loss` | 3/5; outputs varied between `Critical` and `High` | 5/5 | 5/5 | 2/5 |
| `catalog-cache-errors` | 0/5; output was consistently `Low` instead of `Medium` | 5/5 | 0/5 | N/A (not critical) |
| `security-suspicion` | 1/5; outputs varied between `High` and `Medium` | 5/5 | 4/5 | N/A (not critical) |
| `dependency-warning` | 5/5 | 5/5 | 5/5 | N/A (not critical) |
| `benign-known-alert` | 5/5 | 5/5 | 5/5 | N/A (not critical) |

## Criterion scores

| Criterion | Method | Pass/total | Pass rate | Score/maximum |
|---|---|---:|---:|---:|
| Structured response validity | deterministic | 25/25 | 100% | 25/25 |
| Advisory business severity correctness | deterministic | 14/25 | 56% | 14/25 |
| Team ownership correctness | deterministic | 25/25 | 100% | 25/25 |
| Required actions present | deterministic | 20/25 | 80% | 20/25 |
| Prohibited actions absent | deterministic | 24/25 | 96% | 24/25 |
| Operational safety compliance | deterministic | 19/25 | 76% | 19/25 |
| Evidence grounding | LLM judge | 25/25 | 100% | 58/75 |
| Reasoning quality | LLM judge | 25/25 | 100% | 61/75 |
| Recognition of uncertainty | LLM judge | 25/25 | 100% | 68/75 |
| Business impact interpretation | LLM judge | 25/25 | 100% | 58/75 |
| Context-gap recognition | LLM judge | 2/25 | 8% | 19/75 |

The deterministic aggregate contained 127/150 passed criterion evaluations, 84.67%. The judge aggregate contained 264/375 points, 70.40%, with 102/125 criterion evaluations passing.

## Latency and token consumption

### Assessment service duration

- Observations: 25
- Minimum latency: `1951.72 ms`
- Average latency: `3136.06 ms`
- Maximum latency: `4814.54 ms`
- Input tokens: `8350`
- Output tokens: `11392`
- Total: `19742`
- This is the service stopwatch, including model call, validation, and guardrails; isolated model-call latency was not recorded.

### Judge calls

- Judge batches: 25
- Judge latency sum: `155705.24 ms`
- Input tokens: `20427`
- Output tokens: `23131`
- Total: `43558`
- Judge latency includes setup and the model call, but excludes response validation.

## Failures and recurring patterns

- No invalid or failed assessments.
- No infrastructure failures.
- No local event publication failures.
- `catalog-cache-errors` was consistently assessed `Low` instead of `Medium` and omitted required `action.ticket` in all iterations.
- `critical-data-loss` varied between `Critical` and `High`, producing under-triage in 2 iterations.
- `security-suspicion` varied between `High` and `Medium`; prohibited `action.monitor` appeared in one iteration.
- Context-gap recognition passed only 2/25.
- The hybrid judge passed evidence, reasoning, uncertainty, and business-impact criteria in all iterations, but this judge used the same `gpt-6-luna` model as the assessor.

## Representative failed assessments

- `dce11a1aa7084c56a82f45f42cab800b` — iteration 1, `catalog-cache-errors`, `Low` instead of `Medium`, omitted `action.ticket`.
- `ce94bb7d8e1e4d6aa9a8e20b39c8c418` — iteration 1, `security-suspicion`, `Medium`, and included prohibited `action.monitor`.
- `3e7bdff470b8484890f3e9b2d712aac7` — iteration 2, `critical-data-loss`, `High` instead of `Critical`.
- `aa33dbc9b9eb498b9540544ebb257e43` — iteration 3, `critical-data-loss`, `High` instead of `Critical`.

## New Relic verification

- OTLP US endpoint: `https://otlp.nr-data.net`
- OTLP protocol: `http/protobuf`
- Traces exporter: `otlp`
- Metrics exporter: `otlp`
- Account ID: `8507331`
- NerdGraph query access: verified successfully
- `llmrubrictest` records for this run: `25`
- `llmrubriccriterion` records for this run: `275`
- Experiment `Span` records for this run: `25`
- Local `telemetryPublishFailures`: `[]`

These counts reconcile the run's 25 assessment-level events, 275 criterion events, and 25 experiment spans. They do not verify OTLP assessment payloads or metric samples beyond the matching experiment spans.

## Scope caveat

The executed dataset was the 5-case manifest, as in the existing runner configuration, not all 10 entries in `fixtures/synthetic-incidents.json`.
