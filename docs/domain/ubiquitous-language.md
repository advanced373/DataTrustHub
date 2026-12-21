# Ubiquitous language

Part of the [domain handbook](README.md). This is the shared vocabulary of DataTrustHub, as DDD uses the term *ubiquitous language*. Start here
if you are new to the project. Everyone uses these words: users of the product, developers, the AI
agents (`.claude/agents/`), and the issues, PRs, code names and comments.

- If a term is missing, or the code and this page disagree, raise it. Don't invent a synonym.
- Add every new term here, in the same PR that introduces it.

## The business in one page

DataTrustHub is a **data lake with access control**. Today it holds documents only. A user can open
a document only if the rules say so.

The access rules:

1. People have accounts (**users**). Signing up does not create an account: it makes a
   **registration request** that a platform admin approves or rejects (ADR-0026). An **organization** is a tenant, i.e. a company on the platform.
   A user belongs to an organization through a **membership**, as a member, a guest or an
   organization admin (ADR-0014). The platform admin appoints an organization's first organization
   admin; an organization admin adds members and guests, lists them, changes their roles and removes
   them, and any member or guest can leave. Ending a membership revokes the user's clearances in that
   organization (#95).
2. An organization defines **policies**: named areas of access, such as "Project Apollo" or "HR".
   Its organization admins create and delete them.
3. A **data item** (an uploaded document) is either **personal** or **classified**.
   - A **personal** data item is private to the user who uploaded it.
   - A **classified** data item is placed under one policy, at one **classification level**, from
     *Public* up to *Top Secret*.
4. An organization admin gives a member, guest or organization admin of the organization a
   **clearance**: access to one of its policies, up to one classification level. An organization admin
   never grants or changes a clearance of their own; another organization admin does.
5. A user may read a classified data item only if they hold a clearance on its policy at that level or
   higher. The owner has no special right on it: classified data belongs to the organization. Only the
   owner reads a personal data item (ADR-0014).
6. **Need-to-know:** being an admin does not give access to data. If you may not read a data item,
   the system answers as if it did not exist.

Example: Ana has a *Secret* clearance on "Project Apollo".
- She can read Apollo documents marked *Confidential* and *Secret*, but not *Top Secret*.
- She cannot read HR documents at any level.

The rules are recorded in ADR-0011; ADR-0014 changes the read rule for classified data. The
architecture that implements them is in ADR-0012 and [the architecture overview](../architecture/overview.md).

## Domain terms

| Term | Meaning | In code |
|---|---|---|
| **User** | A person with an account. Their role is `User` or `Admin` | `User` |
| **Registration request** | A sign-up waiting for a platform admin's approval: the normalized email address and the password hash, never the plain password. It is not an account and nobody can log in with it; approving it creates the user, rejecting it deletes it. One pending request per email address; a request older than the pending lifetime expires and is deleted. Register answers 202 with the request's id (ADR-0026) | `RegistrationRequest`, `RegisterUser` |
| **Approve a registration request** | The platform admin accepts a pending registration request: the user is created, role `User`, with the request's email and password hash, and the request is deleted, in one save. The requester then logs in with the password they registered with. An expired request cannot be approved (404); an email that already has an account cannot either (409), and the request stays for the admin to reject (R5) | `ApproveRegistrationRequest`, `RegistrationRequest.Approve` |
| **Reject a registration request** | The platform admin deletes a registration request, pending or expired; no user is created and the email can register again | `RejectRegistrationRequest` |
| **Registration notification** | The email the applicant gets after a platform admin approves or rejects their registration request, sent only once the decision is saved. The approval says the account is ready and links the sign-in page; the rejection says the request was not approved. Best effort: a failed send is logged without the email address and not retried, and never changes the decision (ADR-0027) | `IRegistrationNotifier`, `AcsRegistrationNotifier` |
| **Email address** | What a user logs in with, unique per user. Always in its normalized form: surrounding whitespace trimmed and the whole address lower-cased, so `" Ion@Firma.RO "` and `"ion@firma.ro"` are the same address and the same account (U7) | `EmailAddress`, `User.Email` |
| **Password hash** | What is stored instead of a password: a salted, slow hash that carries its algorithm and parameters. Checking a password against it fails, succeeds, or succeeds with a re-hash needed (U8) | `User.HashedPassword`, `IPasswordHasher`, `PasswordVerificationResult` |
| **Re-hash on sign-in** | When a user signs in with the right password and their password hash is in an older format or weaker than configured, the password is hashed again and the new hash replaces the old one, in the same sign-in (U8) | `LoginUser`, `User.ReplacePasswordHash` |
| **Admin** | A user who manages organizations and users; policies and clearances are now managed by organization admins. Admins have no automatic access to data (need-to-know). Under ADR-0014 this role becomes the *platform admin* | `User.Role` |
| **Platform admin** | A user with the `Admin` role. Under ADR-0014 they manage tenants only: create, rename and delete organizations and appoint their first organization admin. Not to be confused with an organization admin | `UserRoles.Admin`, `User.IsAdmin` |
| **Membership** | A user's membership in one organization, with a role there. A user can be a member of several organizations, with at most one membership in each | `Membership` |
| **Membership role** | The role of a membership: member, guest or organization admin | `MembershipRole` |
| **Member** | A membership role: holds clearances, reads and uploads data in the organization | `MembershipRole.Member` |
| **Guest** | A membership role for an external person, added explicitly. Works like a member, but never manages the organization. The guest role is fixed: a guest never changes role, and no member or organization admin becomes a guest; the membership is ended and the person added again instead | `MembershipRole.Guest` |
| **Organization admin** | A membership role that manages one organization: its members, policies and clearances. Write *OrgAdmin* in code only | `MembershipRole.OrgAdmin` |
| **Appoint an organization admin** | The platform admin makes a user the first organization admin of one organization: a new membership, or a member's role changed. Only the first one: when the organization already has an organization admin, its own admins appoint the others, by changing a member's role. The platform admin never appoints themselves, and a guest cannot be appointed (the guest role is fixed). It gives the platform admin no access to the organization | `AppointOrganizationAdmin`, `Membership.AppointOrgAdmin` |
| **Add a member** | An organization admin adds a user to their organization as a member or a guest. A user already in the organization cannot be added again | `AddMember`, `Membership.AddMember`, `Membership.AddGuest` |
| **Change a member's role** | An organization admin makes a member an organization admin, or an organization admin a member; this is how further organization admins are appointed. The guest role is fixed, and the last organization admin cannot be demoted | `ChangeMemberRole`, `Membership.ChangeRole` |
| **Remove a member** | An organization admin ends another user's membership in their organization. It revokes the user's clearances on the organization's policies. The last organization admin cannot be removed | `RemoveMember` |
| **Leave an organization** | A member, guest or organization admin ends their own membership. It revokes their clearances on the organization's policies. The last organization admin cannot leave | `LeaveOrganization` |
| **My organizations** | The organizations the signed-in user belongs to, each with the role of their membership there. A user sees only their own memberships | `ListMyOrganizations` |
| **Find a user by email** | An organization admin looks up a user by their exact email address, to add them as a member or guest. Exact means the same normalized address, so case and surrounding spaces do not matter (U7). Only an exact match: an organization admin can confirm an address they already know, but cannot list or search the users of the platform. The answer says whether the user already has a membership in the organization, and its role | `FindUserByEmail` |
| **Organization** | A tenant: the company that policies, clearances and classified data belong to. The word is never *group*. The old *Group* names in the API and the UI are being renamed (#91) | `Organization` |
| **Rename an organization** | The platform admin gives an organization a new name. The name stays unique across organizations (O1); the organization keeps its id, memberships and policies | `RenameOrganization`, `Organization.Rename` |
| **Policy** | A named area of access inside one organization. Every classified data item belongs to one policy | `Policy` |
| **Rename a policy** | An organization admin gives a policy of their organization a new name. The name stays unique within the organization (P2); the policy keeps its id, organization and clearances, so its classified data items stay readable by the same users | `RenamePolicy`, `Policy.Rename` |
| **Classification level** | A named sensitivity level with a priority: Public (0), Internal, Confidential, Secret, Top Secret (4) | `ClassificationLevel` |
| **Clearance** | Grants a user access to one policy at one classification level, and to every level below it | `Clearance`, `Clearance.Allows` |
| **Grant a clearance** | An organization admin gives a clearance on one of the organization's policies to a member, guest or organization admin of that organization. Never to themselves: another organization admin of the organization must grant it (four-eyes). A user holds at most one clearance per policy | `CreateClearance`, `Clearance.Grant` |
| **Change a clearance** | An organization admin gives a clearance on one of the organization's policies a new name and classification level; the new level applies to data access right away. Its user and policy never change: to move a clearance, revoke it and grant a new one. Never one's own clearance: another organization admin of the organization must change it (four-eyes) | `UpdateClearance`, `Clearance.Change` |
| **Revoke a clearance** | An organization admin removes a clearance on one of the organization's policies. Revoking their own clearance is allowed, because it only removes access. Ending a membership also revokes the user's clearances there | `DeleteClearance` |
| **Data item** | A stored file. Today it is always a document | `DataItem` |
| **Owner** | The user who uploaded a data item. Don't use *uploader* in code | `DataItem.OwnerUserId` |
| **Personal data item** | A data item with no policy, readable by its owner and by the recipients of an active share of it. Its marking is `UNCLASSIFIED` | `DataItem.CreatePersonal` |
| **Classified data item** | A data item with a policy and a classification level | `DataItem.CreateClassified` |
| **Security marking** | The label shown on a data item, e.g. `SECRET` | `DataItem.SecurityMarking` |
| **Read rule** | A user may read a classified data item only if they hold a clearance on its policy at or above its level; its owner has no special right on it. A share of it gives nothing. A personal data item is read by its owner and by the recipient of an active share of it. A deleted data item is read by no one (ADR-0014, ADR-0015, D3″) | `AccessDecisionPoint`, `DataItem.IsReadableBy`; in SQL `DataAccess.VisibleTo` |
| **Access decision** | The answer to "may this user do this action on this resource, now?": permit, or deny with a denial reason. The use case loads the attributes and asks for the decision before it loads the content; without a permit nothing is returned. The rule itself reads no database and no clock (ADR-0032). Used for a download; lists use the SQL form of the read rule | `AccessDecision`, `AccessDecisionPoint.Decide`, `AccessRequest` |
| **Denial reason** | The code that says why an access decision is deny: `Access.ItemDeleted` (wins over the others), `Access.NoClearance`, `Access.LevelTooLow` or `Access.NotOwnerOrRecipient`. It goes to the audit trail only, never to the caller (need-to-know, ADR-0032) | `DenialReasons`, `AuditRecord.ErrorCode` |
| **Delete rule** | A personal data item is deleted by its owner only. A classified data item belongs to its organization (its policy's organization): it is deleted by its owner while they are a member there (any role), or by an organization admin there, even one who cannot read it. A classified data item whose policy no longer exists is deleted by its owner only (ADR-0014, D5′) | `DataItem.MarkDeleted`, `DeletionRights` |
| **Share** | Read access to one data item for one user, the recipient, given by the item's owner: view and download only. It records who shared it, when, an optional expiry date and, once revoked, when. A share of a classified data item grants nothing new: the recipient's clearance must already allow reading it (ADR-0015). The read rule uses active shares (D3″) | `Share` |
| **Share a data item** | The owner gives one user, named by email, read access to a data item that is not deleted, with an optional expiry date. For a classified data item, only while the owner is a member of its organization, and only with a recipient whose clearance allows reading it (S1, S2). At most one active share per data item and recipient (S3) | `ShareDataItem`, `DataItem.IsShareableBy`, `Share.Create` |
| **Recipient** | The user a data item is shared with | `Share.RecipientUserId` |
| **Invalid recipient** | The one answer for every recipient a data item cannot be shared with: an unknown email, the owner themselves, or, for a classified data item, a user whose clearance does not allow reading it. It never says which one, so it does not confirm that an account exists (ADR-0031) | `ShareErrors.InvalidRecipient` |
| **Active share** | A share that is not revoked, not expired, and whose data item is not deleted. Only an active share counts (S5) | `Share.IsActiveAt`, `IShareRepository.HasActiveAsync`, `DataItem.IsReadableBy`, `DataAccess.VisibleTo` |
| **Expiry date** | When a share stops counting. Optional; when given, it is later than the moment of sharing (S4) | `Share.ExpiresAt` |
| **Revoke a share** | The owner ends a share before its expiry date; for a classified data item, only while a member of its organization (S1). A share already revoked, or one the caller may not revoke, answers 404, as if it did not exist. Deleting a data item revokes all its shares; deleting an account removes the shares the user gave or received (`DeleteDataItem`, `DeleteAccount`) | `RevokeShare`, `Share.Revoke`, `IShareRepository.RevokeAllForDataItemAsync` |
| **Shared with me** | The data items shared with the caller through an active share that the read rule lets them read, newest share first (`GET /data/shared-with-me`). A share of a deleted data item, or of a classified data item the caller's clearance does not allow, is not listed. Shares the caller gave are not listed | `ListSharedWithMe`, `IShareQueries.ListSharedWithAsync` |
| **List an item's shares** | The owner sees the active shares of one of their data items, with each recipient's email, to revoke them (`GET /data/{id}/shares`). The same rule as revoking decides who may list (S1); anyone else gets 404, as for a missing data item | `ListDataItemShares`, `DataItem.IsShareableBy`, `IShareQueries.ListActiveForDataItemAsync` |
| **Need-to-know** | An admin cannot bypass the read rule. A data item the user may not read answers 404, so its existence is not revealed | — |
| **Download** | Opening one data item with its content (`GET /data/{id}`). Every download is recorded in the audit trail before the content is returned; if the record cannot be written, nothing is returned | `GetDataItem`, action `DataItem.Download` |
| **Denied read** | An attempt to open a data item that exists (deleted or not) but that the read rule hides from the user. It answers 404 like a missing item, and is recorded with outcome *Denied* and its denial reason. If access is lost after the decision and before the content is loaded, the code recorded is `DataItem.NotFound` | `GetDataItem`, `AuditOutcome.Denied`, `DenialReasons` |
| **Audit trail** | The append-only record of who did what and who read what: every command, also a rejected or failed one, every audited query (ADR-0025), every download and every denied read (ADR-0016). Nothing in it is updated or deleted | `IAuditLog`, `AuditCommandDecorator`, `AuditQueryDecorator`, `GetDataItem` |
| **Audit record** | One entry of the audit trail: when, who (or anonymous), the action, the target, the organization and the outcome. Never a payload, file content, email, password, hash or token | `AuditRecord` |
| **Actor** | Who an audit record says acted: the authenticated user (the sub claim), or nobody (anonymous) when the request carries no token. A successful sign-in is recorded with the signed-in user as its actor, set by the use case once the password is verified; a rejected sign-in and a register stay anonymous. An actor the use case sets wins over the claim | `AuditRecord.ActorUserId`, `AuditScope.SetActor` |
| **Outcome** | How an audited action ended: *Succeeded*; *Rejected* by validation or a domain error, with its error code; *Denied*, a read the user may not make; *Failed*, an exception | `AuditOutcome` |
| **Tenant-level action** | One of the platform's own use cases: `CreateOrganization`, `RenameOrganization`, `DeleteOrganization`, `AppointOrganizationAdmin`, `CreateAccount`, `DeleteAccount`, `RegisterUser`, `ApproveRegistrationRequest`, `RejectRegistrationRequest`, `LoginUser`. Their records are the only ones the platform admin sees in the audit trail. An action inside an organization (members, policies, clearances, data items) is not tenant-level | `TenantLevelActions` (`ListAuditRecords`) |

## Building blocks (DDD / Clean Architecture)

These are the words for how the code is structured (ADR-0012).

| Term | In this project |
|---|---|
| **Domain layer** | `DataTrustHub.Domain`: entities, value objects, domain errors and ports. It has no EF Core and does not reference Infrastructure |
| **Application layer** | `DataTrustHub.Features`: one **use case** per vertical slice, as a command handler or a query handler |
| **Infrastructure layer** | `DataTrustHub.Infrastructure`: the adapters (repositories, read-side queries, mappers, `DContext`) |
| **Presentation layer** | `DataTrustHub.API` (Carter endpoints) and the WebApp |
| **Entity** | A domain object with an identity and behaviour: `User`, `RegistrationRequest`, `Organization`, `Policy`, `Clearance`, `Membership`, `DataItem`, `Share`, and `AuditRecord`, which is only appended |
| **Aggregate root** | An entity that is loaded and saved as a whole, through its own repository. Today every entity is its own aggregate root |
| **Value object** | An immutable object defined by its values: `EmailAddress`, `ClassificationLevel`, `MembershipRole`, `DeletionRights` |
| **Invariant / business rule** | A rule that must always hold. A rule of one aggregate lives in an entity method (`IsReadableBy`, `MarkDeleted`, `CheckCanBeDeletedBy`). A rule that needs other aggregates or the whole set (uniqueness, references, deletion guards) is checked in the use case through repositories. Never in validators. The full list is in [aggregates.md](aggregates.md) |
| **Factory method** | The only way to create a new entity. It applies the entity's rules: `User.Register`, `RegistrationRequest.Submit`, `Policy.Create`, `Clearance.Grant`, `DataItem.CreateClassified`, `Share.Create` |
| **Rehydration** | Rebuilding a stored entity without running its creation rules, through an `internal` constructor that only the persistence mappers can see |
| **Domain error** | An expected rule failure, returned as a `Result` instead of thrown: `UserErrors`, `DataItemErrors`, `MembershipErrors`, `RegistrationRequestErrors`, `ShareErrors` |
| **Port** | An interface the domain or application layer needs, implemented outside it: `I*Repository`, `I*Queries`, `IUnitOfWork`, `IPasswordHasher`, `IAuditLog`, `IRegistrationNotifier` |
| **Adapter** | The Infrastructure implementation of a port |
| **Repository** | A port that loads and stores one aggregate as an entity. Only commands use repositories |
| **Unit of work** | A port that commits all changes of one command in a single transaction: `IUnitOfWork`, implemented by `DContext` |
| **Command / command handler** | A use case that changes state. It loads aggregates, calls their behaviour and saves once (`ICommandHandler`) |
| **Query / query handler** | A use case that only reads (`IQueryHandler`). It uses read models, not aggregates (the CQRS read side, ADR-0012 step 4) |
| **Read side** | The ports query handlers read through: `I*Queries`, declared in `DataTrustHub.Domain/ReadModels` and implemented in `DataTrustHub.Infrastructure/Persistance/ReadModels`. Each method projects straight to read models in SQL, untracked, and applies the SQL forms of the read rule and the delete rule (`DataAccess.VisibleTo`, `DataAccess.DeletableBy`) in the database. DataManagement reads only through it (`IDataItemQueries`, `IClassificationOptionQueries`, `IShareQueries`), and so do the Administration queries on organizations, memberships, policies, clearances, accounts, the user lookup by email, registration requests and the audit trail (`IOrganizationQueries`, `IMembershipQueries`, `IPolicyQueries`, `IClearanceQueries`, `IUserQueries`, `IRegistrationRequestQueries`, `IAuditRecordQueries`); no query handler reads `DContext` (ADR-0012 step 4) |
| **Read model** | A flat record of primitive values built for display, served by an `I*Queries` port. It is not the HTTP response: the query handler maps it to the slice's response |
| **Persistence model** | The shape of an EF table, `Db*` (`DbUser`, `DbDataItem`). It exists only in Infrastructure. Never call it an entity |
| **Mapper** | Converts between a persistence model and an entity (Mapperly). It lives in Infrastructure |
| **Input validation** | Checks on the shape of a request (required fields, length, format), in the slice's `*Validator`. Business rules do not go here |
| **Audited query** | A read that is recorded in the audit trail like a command, because it can reveal something about other users; today only find-user-by-email (ADR-0025). Marked with `IAuditedQuery`, recorded by `AuditQueryDecorator` |
| **Rate limit** | The most requests one caller may make to a route in a time window; over it the API answers 429. Find-user-by-email and share a data item: 10 per minute per caller, one budget for both (ADR-0025, ADR-0031), policy `RateLimitPolicies.UserLookup`. Register: `Registration:PermitsPerHourPerIp` per hour per client address (ADR-0026), policy `RateLimitPolicies.Registration`. For a sign-up made through the WebApp the client address is the browser's, passed with the client key |
| **Client key** | The secret the WebApp and the API share (`Api:ClientKey`, `Registration:TrustedClientKey`). With it the API trusts the browser address the WebApp sends on register; without it the API uses the connection address (ADR-0026) |
| **Decorator** | A cross-cutting step that Scrutor wraps around handlers: validation, and auditing (outermost) around every command handler and every audited query handler |
| **Domain service** | A rule that needs several aggregates and belongs to none of them. There are none yet |
| **Bounded context** | A part of the domain with its own model and language. Today there are three: Identity and Access, Access Governance and Data Management ([bounded-contexts.md](bounded-contexts.md)) |
