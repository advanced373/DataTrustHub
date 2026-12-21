# Aggregates and invariants

Every aggregate, its value objects and the rules it guarantees. Each rule says **where it is
enforced**:

- **Entity:** an invariant of one aggregate, in an entity method. The ideal place.
- **Use case:** a rule that needs other aggregates, or the set of all instances (uniqueness,
  references, deletion guards). It is checked in the command handler through repositories, because
  one entity cannot see the others. If such a rule grows, it moves to a domain service.
- **Validator:** input validation, i.e. the shape of the request. It is listed when a limit
  matters to the business.

Today every entity is its own aggregate root, with its own repository (`I*Repository`). Aggregates
reference each other **by id only**.

## User

*Context: Identity and Access.* A person with an account. Source: `Domain/Users/User.cs`.

| Attribute | Notes |
|---|---|
| `Id` | |
| `Email` | Used to log in. Unique. Always the normalized form of an `EmailAddress` (U7) |
| `HashedPassword` | Never the plain password: a salted, slow hash (`IPasswordHasher`, U8) |
| `Role` | `User` or `Admin` (`UserRoles`) |

**Factory methods:**
- `Register(email, hashedPassword)` creates a `User`.
- `CreateAdmin(email, hashedPassword)` creates an `Admin`.

Both store the normalized address (U7). Rehydration keeps the stored email as it is.

**Behaviour:**
- `PromoteToAdmin()` returns `false` if the user was already an admin.
- `CheckCanBeDeletedBy(requesterId)`.
- `ReplacePasswordHash(hashedPassword)` replaces the stored password hash after a re-hash on sign-in (U8);
  an empty hash throws `ArgumentException` (a programming error).

| # | Invariant / rule | Enforced in |
|---|---|---|
| U1 | An email belongs to at most one user, case-insensitive, ignoring surrounding spaces | Use case: `RegisterUser` (which refuses an email that has an account, and creates a registration request, not a user), `CreateAccount` (`EmailExistsAsync`, which compares the normalized address, U7). Database: unique index on `Email` (`nvarchar(256)`, the stored normalized form); when two concurrent requests both pass the check, the save fails with `UniqueConstraintViolationException`, and `CreateAccount` answers `Account.EmailAlreadyInUse` (409). The admin seed at startup does not map it: it logs the failed seed and promotes the existing user at the next start |
| U2 | An email is at most 256 characters, counted on the trimmed address; a password is at least 8 | Validator: `RegisterUser`, `CreateAccount` |
| U3 | A user cannot delete their own account, so an admin cannot lock everyone out | Entity: `CheckCanBeDeletedBy` → `Account.CannotDeleteOwnAccount` |
| U4 | Login gives the same error for an unknown email and a wrong password, so it does not reveal which emails exist | Use case: `LoginUser` → `User.InvalidCredentials` |
| U5′ | Deleting a user also removes their clearances, their memberships and every share where they are the recipient or the one who shared, and soft-deletes their personal data items, all in one transaction (ADR-0014, ADR-0015). Their classified data items are not touched: they stay with their organization, whose organization admins can delete them (ADR-0014) | Use case: `DeleteAccount` |
| U6 | Startup makes sure the configured admin exists, and promotes that user if needed | Use case: `AdminSeeder` |
| U7 | An email address is normalized: surrounding whitespace trimmed and the whole address lower-cased with the invariant culture, so `" Ion@Firma.RO "` and `"ion@firma.ro"` are the same address and the same account. The normalized form is what is stored, compared, put in the token and returned. Surrounding whitespace alone does not make a request invalid | Value object: `EmailAddress`, used by `User.Register`, `User.CreateAdmin`, `IUserRepository.GetByEmailAsync` / `EmailExistsAsync`, `FindUserByEmail` and the email validators. The migration `NormalizeUserEmails` normalized the emails stored before; it fails, changing nothing, if two users would share an address |
| U8 | A password is stored only as a salted, slow hash (PBKDF2, ASP.NET Core Identity's V3 format, which carries its own parameters). A stored hash in an older format (the unsalted SHA-256 of before) or weaker than configured still signs the user in, and is replaced by a current hash in that same sign-in, saved once. A wrong password changes nothing. An unknown email costs the same hashing work as a real check, so the response time does not reveal it (U4, ADR-0025) | Port: `IPasswordHasher` (`PasswordVerificationResult.SuccessRehashNeeded`), adapter `PasswordHasher`. Entity: `ReplacePasswordHash`. Use case: `LoginUser` |

### Value object: EmailAddress

Source: `Domain/Users/EmailAddress.cs`. It is an immutable `record (Value)`; `EmailAddress.From(email)`
applies the rule U7 and is the only place that implements it. `User.Email` and `RegistrationRequest.Email`
hold its `Value`.

## RegistrationRequest

*Context: Identity and Access.* A sign-up waiting for a platform admin's approval (ADR-0026). It is not an
account: nobody can log in with it, and `Users` holds approved accounts only. Source:
`Domain/Registrations/RegistrationRequest.cs`.

| Attribute | Notes |
|---|---|
| `Id` | Returned by register (202) |
| `Email` | Always the normalized form of an `EmailAddress` (U7) |
| `HashedPassword` | Never the plain password (`IPasswordHasher`) |
| `RequestedAt` | When it was submitted, in UTC |

**Factory method:** `Submit(email, hashedPassword, requestedAt)` stores the normalized address (U7). The time
comes from code (`TimeProvider`), so a time that is not UTC throws.

**Behaviour:** `IsExpired(now, lifetime)` is true when the request is older than the lifetime.
`Approve(now, lifetime)` returns the new `User` (R5), or `RegistrationRequest.NotFound` when the request has
expired.

**Registration notification:** after the single save of an approval or a rejection, the use case emails the
applicant through the port `IRegistrationNotifier` (`NotifyApprovedAsync`, `NotifyRejectedAsync`), adapter
`AcsRegistrationNotifier` (Azure Communication Services Email, the API's managed identity, ADR-0027). A refused
or failed approve or reject sends nothing. Sending is best effort: a failed, throttled or timed-out send (10 s) is
logged as a warning without the email address, never retried, and never changes the outcome or the answer.
Without `Email:Endpoint` or `Email:SenderAddress` the notifier sends nothing and the startup log says so.

The limits come from the `Registration` settings: `PendingRequestLifetimeDays` (default 14),
`PermitsPerHourPerIp` (default 5) and `MaxPendingRequests` (default 100), each at least 1.

| # | Invariant / rule | Enforced in |
|---|---|---|
| R1 | One pending registration request per email address, case-insensitive, ignoring surrounding spaces; an email that already has an account cannot register (U1) | Use case: `RegisterUser` (`IUserRepository.EmailExistsAsync` → `User.EmailAlreadyInUse`, then `IRegistrationRequestRepository.EmailExistsAsync` → `Registration.AlreadyPending`, both 409). Database: unique index on `Email`; a concurrent request that passed the check fails with `UniqueConstraintViolationException`, answered `Registration.AlreadyPending` |
| R2 | A request older than `PendingRequestLifetimeDays` has expired: it is deleted, no longer counts, and its email can register again | Use cases: `RegisterUser` and `ListRegistrationRequests` purge expired requests first (`RemoveExpiredAsync`, a set-based delete that runs at once, outside the unit of work); entity: `IsExpired` |
| R3 | At most `MaxPendingRequests` pending requests: when that many are pending, register answers 503 `Registration.QueueFull` and saves nothing. A soft cap: concurrent registers can pass it by a few | Use case: `RegisterUser` (`CountAsync`, after the purge) |
| R4 | One client address may register at most `PermitsPerHourPerIp` times an hour; over it the answer is 429 | Rate limit policy `RateLimitPolicies.Registration` on `POST /auth/register` |
| R5 | Approving a request creates exactly one user, role `User`, with the request's normalized email and its password hash, reused as it is (never hashed again), and deletes the request, in one save. An unknown or expired request is not approved (404 `RegistrationRequest.NotFound`; an expired one is left for the purge). An email that already has an account is not approved (409 `User.EmailAlreadyInUse`) and the request stays, for the platform admin to reject | Entity: `Approve` (expiry, the user). Use case: `ApproveRegistrationRequest` (`IUserRepository.EmailExistsAsync`; a concurrent account that breaks the unique index on save fails with `UniqueConstraintViolationException`, answered `User.EmailAlreadyInUse`) |

## Organization

*Context: Access Governance.* The body that policies belong to. Source:
`Domain/Organizations/Organization.cs`.

| Attribute | Notes |
|---|---|
| `Id` | |
| `Name` | Unique |

**Factory method:** `Create(name)`.

| # | Invariant / rule | Enforced in |
|---|---|---|
| O1 | Organization names are unique | Use cases: `CreateOrganization` (`NameExistsAsync`) and `RenameOrganization` (`NameExistsForOtherAsync`, which looks only at the other organizations) → `Organization.NameAlreadyInUse` (409); renaming an organization to its current name, or to a new letter case or spacing of it, is not a conflict. Database: unique index on `Name` (`nvarchar(256)`); when two concurrent requests both pass the check, the save fails with `UniqueConstraintViolationException`, and `CreateOrganization` and `RenameOrganization` answer `Organization.NameAlreadyInUse` too |
| O2 | An organization that still has policies cannot be deleted | Use case: `DeleteOrganization` (`AnyInOrganizationAsync`) |
| O3 | Deleting an organization also removes its memberships, in the same transaction | Use case: `DeleteOrganization` (`ListForOrganizationAsync`) |

## Policy

*Context: Access Governance.* A named area of access inside one organization. Source:
`Domain/Policies/Policy.cs`.

| Attribute | Notes |
|---|---|
| `Id` | |
| `Name` | Unique within its organization |
| `OrganizationId` | The owning organization (by id) |

**Factory method:** `Create(name, organizationId)`.

| # | Invariant / rule | Enforced in |
|---|---|---|
| P1 | A policy belongs to an existing organization | Use case: `CreatePolicy`. The organization comes from the route, and the caller must be an organization admin there (C6); deleting an organization ends its memberships (O3), so that check also proves the organization exists (`Organization.NotFound` otherwise) |
| P2 | Policy names are unique within an organization | Use cases: `CreatePolicy` (`NameExistsInOrganizationAsync`) and `RenamePolicy` (`NameExistsForOtherInOrganizationAsync`, which looks only at the organization's other policies) → `Policy.NameAlreadyInUse` (409); renaming a policy to its current name, or to a new letter case or spacing of it, is not a conflict. Database: unique index on (`OrganizationId`, `Name`), `Name` `nvarchar(256)`; when two concurrent requests both pass the check, the save fails with `UniqueConstraintViolationException`, and `CreatePolicy` and `RenamePolicy` answer `Policy.NameAlreadyInUse` too |
| P3 | A policy on which clearances are still granted cannot be deleted | Use case: `DeletePolicy` (`AnyForPolicyAsync`) → `Policy.HasClearances` (409) |
| C6 (policies) | Only an organization admin of X creates, lists, reads, renames and deletes X's policies. The platform admin does not manage policies (ADR-0014) | Use case + authorization: `CreatePolicy`, `ListPolicies`, `GetPolicy`, `RenamePolicy`, `DeletePolicy` on `/organizations/{organizationId}/policies`, checked first (`IsOrgAdminAsync`) → `Organization.NotFound` (404) for anyone else, the platform admin included. A policy of another organization answers `Policy.NotFound` (404), so it is not revealed. For clearances, see C6 (clearances) |

## Clearance

*Context: Access Governance.* Grants a user one classification level on one policy. Source:
`Domain/Clearances/Clearance.cs`.

| Attribute | Notes |
|---|---|
| `Id`, `Name` | |
| `UserId` | The cleared user (by id) |
| `PolicyId` | The policy (by id) |
| `Level` | A `ClassificationLevel` |

**Factory method:** `Grant(name, userId, policyId, level)`.

**Behaviour:** `Allows(policyId, priority)` is true if the clearance is on that policy and its
level's priority is at least `priority`.

| # | Invariant / rule | Enforced in |
|---|---|---|
| C1 | A clearance covers its own level and every lower level, on its policy only | Entity: `Allows` |
| C2 | A clearance references an existing user and an existing policy of the organization | Use case: `CreateClearance` (`IPolicyRepository.GetByIdAsync` and the policy's `OrganizationId`, `IUserRepository.ExistsAsync`) → `Clearance.PolicyNotFound` (404, also for a policy of another organization, so it is not revealed), `Clearance.UserNotFound` (404) |
| C3 | A user holds at most one clearance per policy | Use case: `CreateClearance` (`IClearanceRepository.ExistsAsync`) → `Clearance.AlreadyGranted` (409). Database: unique index on (`UserId`, `PolicyId`); when two concurrent requests both pass the check, the save fails with `UniqueConstraintViolationException`, and `CreateClearance` answers `Clearance.AlreadyGranted` too |
| C4 | A level's priority is never negative | Validator: `CreateClearance`, `UpdateClearance` |
| C5 | A clearance on a policy of organization X is granted only to a user with a membership in X: a member, a guest or an organization admin (ADR-0014) | Use case: `CreateClearance` (`IMembershipRepository.ExistsAsync`) → `Clearance.UserNotMember` (409) |
| C6 (clearances) | Only an organization admin of X grants, lists, reads, changes and revokes clearances on X's policies. The platform admin does not manage clearances (ADR-0014) | Use case + authorization: `CreateClearance`, `ListClearances`, `GetClearance`, `UpdateClearance`, `DeleteClearance` on `/organizations/{organizationId}/clearances`, checked first (`IsOrgAdminAsync`) → `Organization.NotFound` (404) for anyone else, the platform admin included. A clearance on a policy of another organization answers `Clearance.NotFound` (404), and the list shows only clearances on the organization's policies, so neither is revealed |
| C7 | Ending a membership in an organization revokes every clearance of that user on the organization's policies, in the same transaction; clearances on other organizations' policies stay (ADR-0014) | Use case: `RemoveMember`, `LeaveOrganization` (`ClearanceRevocation`, through `IPolicyRepository.ListIdsInOrganizationAsync`); `DeleteAccount` removes all the user's clearances |
| C8 | An organization admin cannot grant a clearance to themselves (four-eyes); another organization admin of the same organization must grant it. Nor can they change their own clearance, because raising one's own level is the same as granting oneself access (ADR-0029). Revoking one's own clearance is allowed, because it only removes access (ADR-0014) | Use case: `CreateClearance` (the user is the caller) → `Clearance.CannotGrantSelf` (409); `UpdateClearance` (the clearance's user is the caller) → `Clearance.CannotChangeOwn` (409) |

**Grant a clearance** (`CreateClearance`, an organization admin of the organization) checks, in this
order: the caller is an organization admin there (C6, `Organization.NotFound`), the policy exists and
belongs to the organization (C2, `Clearance.PolicyNotFound`), the user exists (C2,
`Clearance.UserNotFound`), the user has a membership there (C5, `Clearance.UserNotMember`), the user is
not the caller (C8, `Clearance.CannotGrantSelf`), and the user holds no clearance on the policy yet (C3,
`Clearance.AlreadyGranted`). An organization admin may hold a clearance, but another organization admin
must grant it; so an organization with a single organization admin cannot clear that admin.

**Revoke a clearance** (`DeleteClearance`, an organization admin of the organization) removes a
clearance on one of the organization's policies; the classification level stays, because other
clearances may share it.

**Change a clearance** (`UpdateClearance`, an organization admin of the organization) gives a clearance
on one of the organization's policies a new name and classification level. It checks, in this order: the
caller is an organization admin there (C6, `Organization.NotFound`), the clearance exists on a policy of
the organization (C6, `Clearance.NotFound`), and its user is not the caller (C8,
`Clearance.CannotChangeOwn`). The user and the policy never change: to move a clearance, revoke it and
grant a new one (ADR-0029). A stored level with the same name and priority is reused, and the old level
stays for the other clearances that share it. The new level applies to data access right away (C1).

### Value object: ClassificationLevel

Source: `Domain/Clearances/ClassificationLevel.cs`. It is an immutable `record (Name, Priority)`.
Access compares priorities only.

The standard levels are `ClassificationLevel.Standard`, used for data items:

| Priority | Name |
|---|---|
| 0 | Public |
| 1 | Internal |
| 2 | Confidential |
| 3 | Secret |
| 4 | Top Secret |

## Membership

*Context: Access Governance.* A user's membership in one organization, with a role there
(ADR-0014). Source: `Domain/Memberships/Membership.cs`.

It is its own aggregate, not part of `Organization`: loading every member to change one would make
each command heavy, and concurrent edits would conflict. So M1 and M2 are checked in the use case.

| Attribute | Notes |
|---|---|
| `Id` | |
| `UserId` | The member (by id) |
| `OrganizationId` | The organization (by id) |
| `Role` | A `MembershipRole`: `Member`, `Guest` or `OrgAdmin` |

**Factory methods:**
- `AddMember(userId, organizationId)`
- `AddGuest(userId, organizationId)`
- `AppointOrgAdmin(userId, organizationId)`

**Behaviour:** `ChangeRole(newRole)` returns a `Result`. Changing to the same role succeeds and
changes nothing. A member and an organization admin can swap roles; the guest role never changes
(M3).

| # | Invariant / rule | Enforced in |
|---|---|---|
| M1 | A user has at most one membership per organization | Use case: `AddMember` (`ExistsAsync`) → `Membership.AlreadyMember` (409); `AppointOrganizationAdmin` reuses an existing membership (`GetAsync`). Database: unique index on (`UserId`, `OrganizationId`); when two concurrent requests both pass the check, the save fails with `UniqueConstraintViolationException`, and `AddMember` and `AppointOrganizationAdmin` answer `Membership.AlreadyMember` too (for appoint, a retry gets `Organization.AlreadyHasOrgAdmin`) |
| M2 | An organization always has at least one organization admin, so the last one cannot be removed, demoted or leave | Use case: `ChangeMemberRole`, `RemoveMember`, `LeaveOrganization` (`OrgAdminRule`, `CountOrgAdminsAsync`) → `Membership.LastOrgAdmin` (409). Not `DeleteAccount`: an organization that loses its last organization admin that way gets one again from the platform admin. The migration appoints every platform admin as organization admin of every existing organization |
| M3 | The guest role is fixed: a guest cannot change to another role, and a member or organization admin cannot become a guest. To change it, the membership is ended and the person is added again, so their access is granted again from scratch | Entity: `ChangeRole` → `Membership.GuestRoleIsFixed` (409), e.g. when `AppointOrganizationAdmin` is called for a guest |

**Appoint an organization admin** (`AppointOrganizationAdmin`, platform admin only) checks, in this
order: the organization exists (`Organization.NotFound`), the user exists (`Membership.UserNotFound`),
the user is not the caller (`Membership.CannotAppointSelf`, 409), and the organization has no
organization admin yet (`CountOrgAdminsAsync`, `Organization.AlreadyHasOrgAdmin`, 409). So the platform
admin appoints only the first organization admin, and never themselves; the others are appointed
by the organization's own admins, by changing a member's role. Then a non-member gets a new `OrgAdmin` membership, a member's role is
changed, and a guest is refused (M3).

**Change a member's role** (`ChangeMemberRole`, an organization admin of the organization) checks, in
this order: the caller is an organization admin there (`Organization.NotFound` otherwise, so outsiders
learn nothing), the user has a membership there (`Membership.NotFound`), and, when the role really
changes, that an organization admin being demoted is not the last one (M2, `Membership.LastOrgAdmin`).
The new role is `Member` or `OrgAdmin`; a guest's membership is refused by the entity (M3). The same
role changes nothing. An organization admin may demote themselves while another one remains.

**Remove a member** (`RemoveMember`, an organization admin) and **leave an organization**
(`LeaveOrganization`, the caller, any role) end a membership: the last organization admin is refused
(M2), and the user's clearances on the organization's policies are revoked in the same save (C7). A
caller with no membership in the organization gets `Organization.NotFound` on leave. Leaving is how the
platform admins that the migration made organization admins leave those organizations (ADR-0014).

### Value object: MembershipRole

Source: `Domain/Memberships/MembershipRole.cs`. It is an immutable `record (Name)`, stored by name.
The standard roles are `MembershipRole.Standard`; `FindStandard(name)` returns null for an unknown
name.

| Name | Meaning |
|---|---|
| `Member` | Holds clearances, reads and uploads data |
| `Guest` | An external person, added explicitly; works like a member, but never manages the organization. The role is fixed (M3) |
| `OrgAdmin` | Manages the organization: its members, policies and clearances |

## DataItem

*Context: Data Management.* A stored file. Source: `Domain/DataItems/DataItem.cs`.

| Attribute | Notes |
|---|---|
| `Id`, `Name`, `Size`, `Content` | `Content` is the file as base64 |
| `OwnerUserId` | The user who uploaded it (by id) |
| `SecurityMarking` | `UNCLASSIFIED` for personal items, otherwise the level name |
| `PolicyId`, `ClassificationPriority` | Both set for a classified item, both empty for a personal one |
| `IsDeleted` | Soft delete |

**Factory methods:**
- `CreatePersonal(…)`
- `CreateClassified(…, policyId, level, ownerClearances)`, which returns a `Result`.

**Behaviour:**
- `IsReadableBy(userId, userClearances, userShares, now)`: gathers the attributes and asks `AccessDecisionPoint`
  (`Domain/Access`) for the access decision (D3″)
- `MarkDeleted(requesterId, requesterRights)`. `DeletionRights` carries what the item cannot know: whether its
  organization still exists, and whether the requester is a member or an organization admin there
- `IsShareableBy(requesterId, requesterMembership)` (S1): only the owner of an item that is not deleted shares it
  or revokes its shares; for a classified item, only while a member (any role) of its organization. The use case
  passes the requester's membership there, or null when they are not a member or the policy no longer exists

| # | Invariant / rule | Enforced in |
|---|---|---|
| D1 | A data item is either personal (no policy, no level) or classified (policy and a standard level together). A partial or unknown classification is rejected, never downgraded to personal | Entity: the two factory methods. Use case: `AddDataItem` (`DataItem.IncompleteClassification`, `DataItem.UnknownClassificationLevel`), and Validator. Database: check constraint `CK_DataItems_Classification` (`PolicyId` and `ClassificationPriority` both empty or both set, soft-deleted rows included); the factories make it unreachable from the use cases, so a violation is not mapped to a domain error |
| D2 | An owner may classify only under a policy they hold a clearance on, and at most at that clearance's level | Entity: `CreateClassified` → `DataItem.NotCleared` (400) |
| D3″ | **Read rule:** a classified item is readable only by a holder of a clearance on its policy at or above its level; its owner has no special right on it, and a share of it gives none either. A personal item is readable by its owner and by the recipient of an active share of it. A deleted item is readable by no one (ADR-0014, ADR-0015) | Domain rule: `AccessDecisionPoint.Decide`, the only C# form; it answers permit, or deny with a denial reason (ADR-0032). `GetDataItem` asks it before it loads the content, and the entity method `IsReadableBy` uses it, given the user's clearances and shares and the current time. Its SQL form is `DataAccess.VisibleTo` (Infrastructure, `Persistance/ReadModels`), used by the read side `IDataItemQueries` for the list and again when a permitted download loads its content, and by `IShareQueries` for *Shared with me*. `ReadRuleEquivalenceTests` proves both forms agree (#99) |
| D4 | **Need-to-know:** admins have no bypass. An unreadable item answers 404 (`DataItem.NotFound`), so its existence is not revealed | Entity (D3″) and use cases `GetDataItem`, `ListDataItems` |
| D5′ | **Delete rule:** a personal item is deleted by its owner only. A classified item belongs to its organization (its policy's organization): it is deleted by its owner while they are a member of that organization (any role), or by an organization admin of that organization, even one who cannot read it. A classified item whose policy no longer exists is deleted by its owner only. Anyone else, or deleting twice, gets 404, so the item's existence is not revealed (ADR-0014) | Entity: `MarkDeleted`. Use case: `DeleteDataItem` gathers the requester's rights (`IPolicyRepository`, `IMembershipRepository`). Its SQL form is `DataAccess.DeletableBy` (Infrastructure, `Persistance/ReadModels`), used by `IDataItemQueries` for the `canDelete` flag of list and download |
| D6 | A file is required and is at most 100 MB. Its name is at most 512 characters | Use case: `AddDataItem` (`DataItem.NoFileProvided`, `DataItem.FileTooLarge`), and Validator |
| D7 | The owner must be an existing user | Use case: `AddDataItem` (`DataItem.UserNotFound`) |

## Share

*Context: Data Management.* Read access to one data item for one recipient, given by the item's owner
(ADR-0015, #3). Source: `Domain/Shares/Share.cs`.

It is its own aggregate, not part of `DataItem`: a share is created and revoked on its own, and the
*Shared with me* list is read per recipient. It references the data item and the users by id.

| Attribute | Notes |
|---|---|
| `Id` | |
| `DataItemId` | The shared data item (by id) |
| `RecipientUserId` | The user the item is shared with (by id) |
| `SharedByUserId` | The user who shared it, the item's owner (by id) |
| `SharedAt` | When it was shared, in UTC |
| `ExpiresAt` | Optional expiry date, in UTC; after it the share is ignored |
| `RevokedAt` | When it was revoked, in UTC; empty while it is not revoked |

**Factory method:** `Create(dataItemId, recipientUserId, sharedByUserId, sharedAt, expiresAt)` returns a
`Result`: an expiry date that is not later than `sharedAt` gives `Share.ExpiryNotAfterSharedAt` (400, S4).

**Behaviour:**
- `IsActiveAt(now)` is true when the share is not revoked and has no expiry date or one later than `now`
  (S5).
- `Revoke(revokedAt)` sets `RevokedAt`. A share already revoked answers `Share.NotFound`, as if it did not
  exist, and keeps its first revocation time.

**Use cases:** `ShareDataItem` (`POST /data/{id}/shares` with `{ recipientEmail, expiresAt? }`, 201 with
`{ shareId }`) names the recipient by email and is rate limited by the `UserLookup` policy; `RevokeShare`
(`DELETE /data/{id}/shares/{shareId}`, 204). Both are audited with the data item as target and, for a
classified item, the organization of its policy (ADR-0016, ADR-0031). Two queries, not audited, read
through `IShareQueries`: `ListSharedWithMe` (`GET /data/shared-with-me`, the caller's active received shares
of items the read rule lets them read) and `ListDataItemShares` (`GET /data/{id}/shares`, the active shares
of one item, for whoever may revoke them: S1).

The repository `IShareRepository` also covers what the use cases need beyond one share:
`HasActiveAsync(dataItemId, recipientUserId, now)` for S3, `RevokeAllForDataItemAsync` when an item is
deleted, and `RemoveAllForUserAsync` (the user as recipient or as the one who shared) for account deletion.
Every change is saved through `IUnitOfWork`.

**Cascades** (ADR-0015), each in the same save as the deletion that causes it:
- `DeleteDataItem` revokes every share of the deleted item at the moment of deletion
  (`RevokeAllForDataItemAsync`); a share already revoked keeps its earlier revocation time, and shares of
  other items are not touched. A refused delete revokes nothing.
- `DeleteAccount` removes every share where the user is the recipient or the one who shared
  (`RemoveAllForUserAsync`); other users' shares stay. A refused account deletion removes nothing.

| # | Invariant / rule | Enforced in |
|---|---|---|
| S1 | Only the owner shares or revokes. For a classified item, only while a member of its organization. A deleted item is neither shared nor are its shares revoked | Entity: `DataItem.IsShareableBy`. Use case: `ShareDataItem`, `RevokeShare` and the query `ListDataItemShares` gather the requester's membership in the item's organization (`IPolicyRepository`, `IMembershipRepository`). Anyone else gets 404: `DataItem.NotFound` on share and on listing an item's shares, `Share.NotFound` on revoke, as for a missing item or share, a share of another item, or a share already revoked |
| S2 | A classified item is shared only with a recipient whose clearance allows reading it | Use case: `ShareDataItem`, through `Clearance.Allows` → `Share.InvalidRecipient` (400). An unknown email and the owner's own email get the same answer, so it never says why (ADR-0031) |
| S3 | At most one active share per data item and recipient | Use case: `ShareDataItem`, through `IShareRepository.HasActiveAsync` → `Share.AlreadyShared` (409). A revoked or expired earlier share does not count |
| S4 | An expiry date, if given, is later than the moment of sharing | Entity: `Create` → `Share.ExpiryNotAfterSharedAt` (400) |
| S5 | A share is active if it is not revoked, not expired, and its data item is not deleted | Entity: `IsActiveAt` (revocation and expiry); `IShareRepository.HasActiveAsync` applies the same comparison in the database. The deleted item is checked by the read rule (D3″) |

Database: table `Shares`, indexed on `RecipientUserId` (*Shared with me*) and on (`DataItemId`,
`RecipientUserId`) (S3). A foreign key to `DataItems`; none to `Users`, as for `DataItem.OwnerUserId`, so a
share never blocks an account deletion.

## AuditRecord

*Cross-cutting: the audit trail (ADR-0016).* One entry of the audit trail: who did what, on which
target, in which organization, with which outcome. Source: `Domain/Auditing/AuditRecord.cs`. It is not
changed by any use case; it is only appended through the `IAuditLog` port, and read by the two audit
trail queries (A9) through the read-side port `IAuditRecordQueries`, which has no write method.

| Attribute | Notes |
|---|---|
| `Id` | |
| `OccurredAt` | When the command or access completed, in UTC |
| `ActorUserId` | The user who did it (by id); empty for an anonymous action (register, a rejected log in) |
| `Action` | The command name without the `Command` suffix, e.g. `DeleteDataItem`, or the access name `DataItem.Download`; at most 128 characters (`AuditRecord.ActionMaxLength`) |
| `TargetType`, `TargetId` | What the action was on, e.g. `DataItem` and its id; both set or both empty |
| `OrganizationId` | The organization the action ran in, when there is one (by id) |
| `Outcome` | An `AuditOutcome`: `Succeeded`, `Rejected`, `Denied` or `Failed`, stored by name |
| `ErrorCode` | The error code of a `Rejected` or `Denied` action, the exception type name of a `Failed` one |

**Factory method:** `Create(occurredAt, actorUserId, action, targetType, targetId, organizationId,
outcome, errorCode)`. Its arguments come from code, not from user input, so a broken rule throws.

| # | Invariant / rule | Enforced in |
|---|---|---|
| A1 | An audit record has an action, a UTC time, a target type and target id together or neither, and an error code only when the outcome is not `Succeeded` | Entity: `Create` |
| A2 | It holds nothing else: never a command's payload, file content, emails, passwords, hashes or tokens. Register and a rejected sign-in are recorded anonymous, with the outcome only; a successful sign-in is recorded with the signed-in user as actor, still with no email | Entity (no such attributes), `AuditCommandDecorator`, and `LoginUserHandler` through `AuditScope.SetActor` |
| A3 | **Append-only:** no use case updates or deletes an audit record | Port: `IAuditLog` has `AppendAsync` only |
| A4 | Every command leaves a record, also when validation or a domain rule rejects it, or when it throws; queries are not audited by a decorator (data access: A7) | `AuditCommandDecorator`, the outermost decorator of every command handler. An exception is recorded as `Failed` and rethrown unchanged; a failed audit write is logged and does not change the command's answer |
| A5 | The trail survives a failed command: the record is saved on its own, after the command, never in the command's unit of work | Adapter: `AuditLog` writes through its own short-lived `DContext` |
| A6 | No foreign keys: a record outlives the users, organizations and data items it names | Database: table `AuditRecords`, indexed on `OccurredAt` and on (`OrganizationId`, `OccurredAt`) |
| A7 | **Data access is audited by the read use case:** every download, and every denied read (an item that exists, deleted or not, but the read rule hides), leaves a `DataItem.Download` record on the `DataItem`, with the organization of its policy when that policy exists. A denied read records `Denied` with its denial reason: `Access.ItemDeleted`, `Access.NoClearance`, `Access.LevelTooLow` or `Access.NotOwnerOrRecipient` (ADR-0032), or `DataItem.NotFound` when access is lost between the decision and the loading of the content; the answer stays the same 404, so existence is not revealed. A missing item is not an access and leaves no record. Lists are not audited | Use case: `GetDataItem` (the download), through `IAuditLog` |
| A8 | **Downloads fail closed:** the record is appended before the content is returned; if the audit write fails, the request fails and no content leaves. A denied read whose record cannot be written is logged (action, outcome, target, actor and exception type only) and still answers 404, so a failing audit store does not reveal existence. Commands differ: their change is already saved, so a failed audit write is only logged (A4) | Use case: `GetDataItem` |
| A9 | **Who sees what:** an organization admin sees their organization's records (`OrganizationId` is the organization); the platform admin sees the tenant-level actions only (`CreateOrganization`, `DeleteOrganization`, `AppointOrganizationAdmin`, `CreateAccount`, `DeleteAccount`, `RegisterUser`, `ApproveRegistrationRequest`, `RejectRegistrationRequest`, `LoginUser`), never a tenant's trail. Anyone else gets `404 Organization.NotFound` (organization trail) or `403` (platform trail). Both list the newest 200 records first, filtered by actor, action and date range; the only thing returned about a user is the actor's email | Use cases: `ListOrganizationAuditRecords` (`IsOrgAdminAsync` first), `ListAuditRecords` (`/admin`, platform admin role) |
| A10 | A user never sees their own records through these routes: no route lists a user's records for that user, only for an organization admin or the platform admin, because a record of a refused read can name the organization of an item the user may not read (need-to-know, ADR-0011) | Use cases: no "my records" route; each route is scoped by role, not by actor |

The organization and the target come from the command, when it declares them (`IOrganizationScopedCommand`,
`ITargetedCommand`). When only the use case learns them while it runs, its handler fills the request's
`AuditScope`, which wins: `AddDataItem` sets the new item and, for a classified item, its organization;
`DeleteDataItem` sets the organization of a classified item whose policy exists.

## Known gaps

These are findings, not decisions. Each one needs an issue before it changes.

- **Clearance levels are free-form** (C4): any name, and any priority from 0 upwards. Data items,
  however, use only the standard levels. Should a clearance accept only `ClassificationLevel.Standard`?
- **Deleting a policy ignores its data items** (P3 checks clearances only). Classified items under a
  deleted policy become readable by no one, because no clearance on that policy remains (D3″). They
  have no organization any more, so no organization admin can delete them and membership cannot be
  checked: only their owner can delete them (D5′), by id through the API, since no page lists them.
- **An organization admin without a clearance cannot see what they may delete** (D5′). They can delete
  a classified item of their organization only by its id through the API: the WebApp lists readable
  items only (D3″), because the names of unreadable items can be sensitive.
- **Two error codes for one rule** (U1): `User.EmailAlreadyInUse` on register and
  `Account.EmailAlreadyInUse` on admin create.
- **M2 is checked, not locked:** the last-organization-admin rule is checked in the use case
  (`CountOrgAdminsAsync`). Two organization admins who demote or remove each other, or leave, at the
  same moment can both pass the count and leave the organization with none. The platform admin can
  then appoint one again.
- **Uniqueness is checked first, then constrained:** U1, O1, P2, C3 and M1 are checked before saving
  and enforced by a unique index. The index compares under the column collation, as the checks do:
  with SQL Server's default case-insensitive collation, O1 and P2 names that differ only in letter case
  or trailing spaces count as the same name. No uniqueness rule is only checked any more.
