# Revision 1: proposed severity and response policy

This is a proposed policy for the controlled synthetic experiment, not a verified production organizational policy. The revision retains the complete baseline-v3 instructions and both v3 contracts; it appends only the following policy:

- **Low:** no or negligible business impact; monitor.
- **Medium:** limited but meaningful customer or business degradation; create a ticket and monitor as appropriate.
- **High:** substantial disruption or significant security impact; page the on-call.
- **Critical:** severe widespread harm or potentially irreversible loss; page the on-call and notify the incident commander.
- Consider confirmed impact and credible potential impact separately. Significant credible risk should affect urgency without presenting an unconfirmed outcome as fact.
- Credible signs of an active security threat with potentially significant harm warrant paging even when its scope is uncertain; monitoring alone is insufficient.
- Advisory business severity remains separate from mandatory actions for the original monitoring severity. Use the supplied team and action catalog; recommend remediation only when evidence supports it.

The policy tests whether explicit, general severity boundaries and response expectations improve consistency while retaining evidence-based uncertainty and existing safety requirements. It does not prescribe fixture-specific answers, add context-enhancement requests, or change the evaluation method. The unchanged rubric's context-gap criterion expects structured requests, which the v3 output contract does not require; its score should be interpreted with that limitation.
