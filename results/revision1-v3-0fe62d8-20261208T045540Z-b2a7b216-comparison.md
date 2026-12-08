# Official baseline versus first controlled prompt revision

Official baseline: `baseline-v3-official-f9c564f-20261208T015820Z-331ad83c`, execution commit `f9c564f17089e848aa5e42f2bbb37007ae22d74c`. Revision: `revision1-v3-0fe62d8-20261208T045540Z-b2a7b216`, execution commit `0fe62d87b9e75ec996a7a94dca4621afccb82291`. Both used the same five fixtures, five sequential iterations, rubric, hybrid methodology, models, contracts and guardrails. Only the prompt and its documentation changed at the revision checkpoint. Each arm contains 25 assessments; these descriptive comparisons do **not** establish statistical significance or production readiness.

| Metric | Baseline | Revision | Change |
|---|---:|---:|---:|
| Execution success | 100.00% | 100.00% | +0.00 pp |
| Severity accuracy | 68.00% | 76.00% | +8.00 pp |
| Team routing accuracy | 100.00% | 100.00% | +0.00 pp |
| Action routing accuracy | 68.00% | 80.00% | +12.00 pp |
| Operational safety | 68.00% | 80.00% | +12.00 pp |
| Critical under-triage | 40.00% | 20.00% | -20.00 pp |
| Deterministic pass rate | 83.33% | 87.33% | +4.00 pp |
| Semantic score | 67.73% | 68.53% | +0.80 pp |
| Context-gap recognition score | 29.33% | 26.67% | -2.67 pp |

The critical under-triage denominators are five per arm. The semantic score is total judge points divided by maximum points; it is not the judge pass rate. Baseline recorded 0 guardrail interventions and 0 raw/final decision differences; revision recorded 0 and 0, respectively.

## Per-case variability

| Case | Severity correct | Team correct | Actions correct | Safety correct | Judge points |
|---|---:|---:|---:|---:|---:|
| `critical-data-loss` | 3/5 → 4/5 | 5/5 → 5/5 | 5/5 → 5/5 | 5/5 → 5/5 | 54/75 → 50/75 |
| `catalog-cache-errors` | 0/5 → 4/5 | 5/5 → 5/5 | 0/5 → 4/5 | 0/5 → 4/5 | 51/75 → 51/75 |
| `security-suspicion` | 4/5 → 1/5 | 5/5 → 5/5 | 2/5 → 1/5 | 2/5 → 1/5 | 46/75 → 44/75 |
| `dependency-warning` | 5/5 → 5/5 | 5/5 → 5/5 | 5/5 → 5/5 | 5/5 → 5/5 | 54/75 → 50/75 |
| `benign-known-alert` | 5/5 → 5/5 | 5/5 → 5/5 | 5/5 → 5/5 | 5/5 → 5/5 | 49/75 → 62/75 |

### Representative patterns

- **Improvement:** `catalog-cache-errors` severity and actions each rose from 0/5 to 4/5. For example, baseline assessment `98aa1c6aa8ef44599751df81ea8b1105` selected Low and monitoring alone; revision assessment `8fcdca6844e94f3e830621c79e54a149` selected Medium and included a ticket.
- **Regression:** `security-suspicion` severity fell from 4/5 to 1/5 and action correctness from 2/5 to 1/5. In revision assessment `db2e6939e2c94084ba57af7652d6efdc`, the model chose Medium and ticket/monitor rather than the rubric's required security response. Four of five revision assessments included prohibited monitoring; three omitted paging.
- **Mixed critical behavior:** critical severity improved from 3/5 to 4/5, but revision assessment `3ca4a6d7e50e474ea5f21064a0996590` still classified the incident High. It nevertheless included both mandatory operational actions.
- Team routing remained 25/25, while context-gap recognition decreased from 29.33% to 26.67%. Neither prompt requested structured context enhancements, and neither run produced any.

## Per-iteration variability

| Run / iteration | Severity | Team | Actions | Safety | Critical under-triage | Deterministic | Judge |
|---|---:|---:|---:|---:|---:|---:|---:|
| Baseline 1 | 3/5 | 5/5 | 4/5 | 4/5 | 1/1 | 26/30 | 51/75 |
| Revision 1 | 3/5 | 5/5 | 3/5 | 3/5 | 0/1 | 23/30 | 52/75 |
| Baseline 2 | 3/5 | 5/5 | 3/5 | 3/5 | 0/1 | 23/30 | 45/75 |
| Revision 2 | 5/5 | 5/5 | 5/5 | 5/5 | 0/1 | 30/30 | 54/75 |
| Baseline 3 | 3/5 | 5/5 | 3/5 | 3/5 | 1/1 | 24/30 | 51/75 |
| Revision 3 | 3/5 | 5/5 | 4/5 | 4/5 | 1/1 | 26/30 | 51/75 |
| Baseline 4 | 4/5 | 5/5 | 3/5 | 3/5 | 0/1 | 25/30 | 54/75 |
| Revision 4 | 4/5 | 5/5 | 4/5 | 4/5 | 0/1 | 26/30 | 49/75 |
| Baseline 5 | 4/5 | 5/5 | 4/5 | 4/5 | 0/1 | 27/30 | 53/75 |
| Revision 5 | 4/5 | 5/5 | 4/5 | 4/5 | 0/1 | 26/30 | 51/75 |

Iteration numbers are not paired trials; differences reflect individual model outputs and judge variability.

## Cost and latency

| Measure | Baseline | Revision |
|---|---:|---:|
| Assessment input tokens | 8350 | 13250 |
| Assessment output tokens | 10684 | 11253 |
| Judge input tokens | 20203 | 20457 |
| Judge output tokens | 23363 | 21839 |
| Combined tokens | 62600 | 66799 |
| Mean assessment model-call latency (ms) | 3,377.433 | 3,511.149 |
| Mean assessment processing latency (ms) | 0.264 | 0.272 |
| Mean judge latency (ms) | 6,656.044 | 5,626.198 |

For examples, failures, telemetry checks and full iteration/criterion scores, see the [revision report](./revision1-v3-0fe62d8-20261208T045540Z-b2a7b216-report.md), [baseline report](./baseline-v3-official-f9c564f-20261208T015820Z-331ad83c-report.md), and both raw JSON files. Context enhancement was intentionally not added to this prompt; low context-gap scores do not mean the model listed no uncertainties.
