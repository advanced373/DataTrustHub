# ADR-0031: The owner names a share's recipient by email

- **Status:** Accepted
- **Date:** 2026-12-03
- **Related:** #3; [ADR-0015](0015-sharing-data-items.md), [ADR-0025](0025-rate-limiting-and-audited-queries.md)

## Context

ADR-0015 lets the owner of a data item share it with one recipient. It does not say how the owner
names that recipient. A regular user has no way to learn another user's id: only admins can look users
up (ADR-0025). Naming the recipient by email is what users expect, but it lets any signed-in user check
whether an account exists. For a classified item, a refused share would also tell the owner whether
the recipient holds a clearance that allows reading it (S2).

The user decided on 2026-12-03.

## Decision

1. **The share request names the recipient by email:**
   `POST /data/{id}/shares` with `{ recipientEmail, expiresAt? }`. The email is normalized as everywhere
   else (U7).
2. **One answer for every refused recipient.** An unknown email, the owner themselves, and (for a
   classified item) a recipient without a clearance that allows reading the item all get the same
   `400 Share.InvalidRecipient`. The answer does not say which of these applies.
3. **The endpoint is rate limited by the `UserLookup` policy** (ADR-0025). It shares one budget per
   caller with the find-user-by-email lookup, because both can confirm that an account exists.
4. A refused share is audited like every other failed command (ADR-0016).

## Alternatives considered

- **Name the recipient by user id.** Rejected: it leaks less, but a regular user has no way to find
  the id, so the share dialog would not be usable.
- **For a classified item, offer only members of its organization.** Rejected: it is more complex,
  and point 3 of ADR-0015 allows sharing a personal item with any user of the platform.
- **A different error per reason (unknown user, not cleared).** Rejected: it would tell the owner
  whether an account exists and whether a person is cleared.

## Consequences

- Any signed-in user can still find out whether an email has an account, at most as often as the
  `UserLookup` rate limit allows. For a classified item, the owner can find out whether a person is
  cleared for it. That person must already hold a clearance on the item's policy, so the owner learns
  no more than the item's organization already lets them see.
- The share dialog in the WebApp only needs an email field.
