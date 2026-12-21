# ADR-0033: Security labels bound to files, with STANAG 4774/4778 as the first format

- **Status:** Accepted
- **Date:** 2026-12-21
- **Related:** ADR-0032 (attribute-based access decisions), [ADR-0011](0011-data-access-by-policy-and-classification-level.md), [ADR-0012](0012-clean-architecture-with-vertical-slices.md), [ADR-0029](0029-what-may-be-updated-on-organizations-policies-and-clearances.md)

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
7. **A trusted label sets the minimum level.** The uploader cannot lower it:

   | Case | Answer |
   |---|---|
   | The uploader is not cleared for the label's level | refused, and audited |
   | The chosen level is below the label's | a warning that names the label's level; the upload goes on only at that level, once the uploader accepts it |
   | The chosen level equals the label's | uploaded |
   | The chosen level is above the label's | a warning, then uploaded at the chosen level |
   | The uploader chose *personal* | not allowed; the file must be uploaded as classified |

   The API enforces this, not only the UI. A warning saves nothing: the client sends the upload again with
   the level that was accepted, everything is checked again, and the audit trail records the acceptance.
   The acceptance names the level, so the trail shows what the user agreed to.
8. **An untrusted label is only a hint:** the uploader is warned that the marking cannot be verified, and
   chooses the level.

## Alternatives considered

- **Move the attributes from the database into the file.** Rejected: lists filter by them in SQL, and
  revoking access must not require rewriting files.
- **Let the uploader accept a lower level.** Rejected: anyone could declassify a document alone.
  Lowering a level will be its own use case, with a reason and a second person's approval.
- **Raise the level without asking.** Rejected: the uploader would not know how the file was stored.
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
- what happens when the label's policy was deleted, or is not the one chosen at upload.
