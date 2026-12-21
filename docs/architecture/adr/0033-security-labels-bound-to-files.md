# ADR-0033: Security labels bound to files, with STANAG 4774/4778 as the first format

- **Status:** Accepted
- **Date:** 2026-12-21
- **Related:** [ADR-0032](0032-attribute-based-access-decisions.md), [ADR-0011](0011-data-access-by-policy-and-classification-level.md), [ADR-0012](0012-clean-architecture-with-vertical-slices.md), [ADR-0029](0029-what-may-be-updated-on-organizations-policies-and-clearances.md)

## Context

The policy and classification level of a data item live only in the database. Once a file is downloaded,
nothing in it says how sensitive it is, and a file that comes back is classified again by hand.

Data-centric security starts with a label that travels with the file. Several formats exist:

- **STANAG 4774/4778** (NATO): 4774 defines the label, 4778 how it is bound to the data. The label's
  structure is generic: an organization can define its own policy and levels.
- **OpenTDF** (open source): an encrypted container with attribute-based access. It has no official .NET
  SDK today.
- **Microsoft Information Protection (MIP)**: labels in Office and PDF files, widely used, proprietary.

The user decided on 2026-12-21.

## Decision

1. **The domain has its own neutral `SecurityLabel`:** organization, classification level, categories
   and issuer. It names no standard. Each format is an adapter in Infrastructure, behind a port.
2. **Only attributes of the file go in the label.** Clearances, memberships, sign-in strength and other
   attributes of the user or the request never do; they are evaluated at the moment of access (ADR-0032).
3. **The database stays the source of truth inside the system.** Access decisions and lists use it, not
   the label. The label is made from it at download.
4. **STANAG 4774/4778 is the first format.** The mapping is:

   | 4774 | DataTrustHub |
   |---|---|
   | Policy identifier (who defines the markings) | `Organization` |
   | Classification | `ClassificationLevel` |
   | Category | `Policy` |

   A label carries the ids of the organization and the policy next to their names, because both can be
   renamed (ADR-0029).
5. **The first binding is detached:** the label is a separate signed file that holds the hash of the data
   file. The data file is not changed, so any signature it already has stays valid. Embedding the label
   in the file comes later.
6. **At upload, a label is trusted only if its signature is valid, its hash matches and its issuer is
   known.** At first the only known issuer is DataTrustHub itself.
7. **A trusted label fixes the classification.** The upload form shows the label's level and policy
   already filled in and read-only, and says that they come from the label. The uploader can neither lower
   nor raise the level, and cannot choose *personal*. Uploading the file is the acceptance of what the form
   shows.

   | Case | Answer |
   |---|---|
   | The uploader is cleared for the label's policy and level | uploaded as the label says |
   | The uploader is not cleared for them | refused, and audited |
   | The request names another level or policy, or *personal* | refused, and audited |

   **The API enforces this, not the form**: a read-only field can be bypassed by calling the API directly.
   The form asks the API to read the label first, which saves nothing; at upload the API reads and checks
   the label again.
8. **An untrusted label is only a hint:** the form fills in its level if it can be matched, leaves the
   fields editable, and warns that the marking cannot be verified.

## Alternatives considered

- **Move the attributes from the database into the file.** Rejected: lists filter by them in SQL, and
  revoking access must not require rewriting files.
- **An editable level, with a warning when it differs from the label.** Rejected: if a lower level can be
  accepted, anyone could declassify a document alone; if it cannot, the choice is only apparent. Changing
  the level of a labelled file will be its own use case, with a reason and a second person's approval.
- **OpenTDF as the first format.** Postponed: it is the candidate for encrypting files, after labels work.
- **MIP as the first format.** Postponed: reading MIP labels, as untrusted hints, can be added later.
- **C2PA.** Rejected: it proves where content comes from, not who may read it.

## Consequences

**Easier:**
- A file keeps its marking outside the system, and a change to the file or the label is detected.
- Another format is one more adapter; the access rules do not change.

**Harder:**
- **A label does not protect the content.** Anyone who has the file can read it. That needs encryption.
- A detached label can be separated from its file or left out at upload.
- A label can itself be sensitive, since it names the policy and the level.
- The word *policy* means something else in 4774. The glossary gets the new terms together with the code.

**To settle before the code:**
- the text of both standards must be checked: this ADR relies on secondary sources;
- where the signing key is kept and how it is replaced;
- what happens when the label's policy no longer exists.
