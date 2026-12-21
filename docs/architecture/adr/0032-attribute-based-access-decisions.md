# ADR-0032: Attribute-based access decisions, made in process with a reason

- **Status:** Accepted
- **Date:** 2026-12-21
- **Related:** [ADR-0011](0011-data-access-by-policy-and-classification-level.md), [ADR-0012](0012-clean-architecture-with-vertical-slices.md), [ADR-0014](0014-organizations-as-tenants-with-memberships.md), [ADR-0015](0015-sharing-data-items.md), [ADR-0016](0016-audit-trail-for-commands-and-data-access.md)

## Context

The read rule (D3″) already compares attributes: the clearance's policy and level against the data
item's. It exists in two forms, `DataItem.IsReadableBy` and the SQL filter `DataAccess.VisibleTo`, and
a test keeps them in line. A download is decided by the SQL filter alone. This has two limits:

- a refused item is only missing from the result, so the audit trail says *Denied* but not why;
- a condition that is not stored data, such as how the user signed in, does not fit in the filter.

We want to add such attributes to files first, and to let other applications use the same decisions
later. The user decided on 2026-12-21.

The terms used here: the **policy decision point (PDP)** answers permit or deny, and the **policy
enforcement point (PEP)** is the code next to the data that asks and applies the answer. "Policy" in
these two names means access rules in general, not the domain term `Policy`.

## Decision

1. **A download is decided by a PDP that runs in process.** It is a pure domain rule: the use case
   loads the attributes through ports and passes them in. It has no database or HTTP access.
2. **The use case is the PEP.** It asks for a decision before it loads the file content, and returns
   nothing without a permit. If the decision cannot be made, access is refused (fail closed).
3. **The contract follows the information model of the OpenID AuthZEN Authorization API 1.0:** subject,
   action, resource and context in; a decision and a reason out. Only the model is used, not its HTTP
   API. The contract does not mention files, so another kind of resource can use it.
4. **The reason goes to the audit trail only.** It is a code, stored in the audit record's error code.
   The caller still gets the same 404 as for a missing item (need-to-know).
5. **New attributes only restrict.** For a classified data item, the clearance stays mandatory. No
   attribute can grant access that the read rule refuses.
6. **Lists keep the SQL filter**, for the attributes that are stored. The test that compares the two
   forms stays, and covers every stored attribute that is added.
7. **Rules are written in C# and tested.** There is no policy language and no rule editor.
8. **Attributes are added one at a time**, in this order: an expiry date on the clearance, the strength
   of the sign-in (MFA), then releasability (which organizations may receive an item).

The first step changes no access: the same rule, plus the reason in the audit trail.

## Alternatives considered

- **Keep only the SQL filter.** Rejected: it cannot say why it refused, and conditions about the request
  do not belong in it.
- **A separate PDP service now.** Rejected: there is one consumer. It would add a network call and a new
  way to fail to every download. The contract allows moving it out later.
- **A policy engine (OPA, Cedar, OpenFGA).** Rejected for now: the rules are few and already tested in
  C#, and lists would still need their SQL form.
- **Show the reason to the caller.** Rejected: it would confirm that a hidden item exists.

## Consequences

**Easier:**
- An organization admin can see in the audit trail why a read of the organization's data was refused.
- A new attribute has one place where it is decided, and streaming or other applications can become
  further PEPs.

**Harder:**
- A stored attribute is still written twice, in C# and in SQL. The equivalence test is what keeps this
  safe.
- A download reads the attributes first and the content second.

**Still open:** when a sign-in is too weak for an item the user is cleared for, the user should be asked
for MFA instead of getting a 404. That exception to need-to-know gets its own ADR with the MFA work.
