# TTRPGMaker - Project Handoff (v2)

This supersedes the original handoff. Where the two disagree, this one is current.

## What this is

A website for building custom tabletop RPGs and characters. Almost everything on a character sheet (stats, resources, combat actions, rules like size or breathing) is an **ability**: a named, described thing with typed **attributes**. Attributes are plain values or **formulas** that reference other attributes (`this.[X]` on the same ability, or `[Ability Name].[X]` on another). Users build **packages** (ability libraries plus default character templates), create characters from them, and publish and share abilities, packages and characters on a community page where others can copy them into their own work.

## Stack

- Backend: ASP.NET Core (.NET 8), C#
- Database: PostgreSQL via EF Core + Npgsql (local native Windows install, no Docker)
- Frontend: React + Tailwind (NOT started)
- Formula language: custom lexer / parser / evaluator
- Auth: hand-rolled (BCrypt + JWT + DB-backed refresh tokens). Not ASP.NET Identity.

## Working agreement with the developer

- The developer runs and tests on their own Windows machine (API at `http://localhost:5063`, tested in Postman). The project lives in `C:\Code\TTRPGMaker`, with git set up.
- They want the API properly RESTful. Complexity is fine: "simplicity is never a concern, I want the final product to match my vision."
- **Ask before coding** when a product decision is not 100% certain, so large amounts of code are not regenerated. The developer has explicitly invited questions.
- Run `dotnet build` and the tests before saying something is done.
- `dotnet ef database update` can be run without asking. Keep the number of migrations low: add one migration per feature, after all of that feature's code changes are done, then apply it. Still ask before anything else destructive against the local database.
- **Never print or paste `src/TTRPGMaker.Api/appsettings.Development.json`** (JWT signing key and DB password). It is gitignored. Do not commit it.
- Do not tell the developer a bug is fixed unless it was built or run. Past incidents: I wrongly blamed a reserved word for a 400 that was really a missing `JsonStringEnumConverter`, and an EF `OrderBy` on a projected record failed at runtime where a stub check could not see it.

## Solution structure

```
TTRPGMaker.sln
src/
  TTRPGMaker.Domain/    entities, enums, shared interfaces (no external deps)
  TTRPGMaker.Formulas/  formula engine (lexer, parser, evaluator) - COMPLETE
  TTRPGMaker.Data/      EF Core DbContext + IEntityTypeConfiguration classes + migrations
  TTRPGMaker.Api/       ASP.NET Core Web API
    Auth/               AuthController, AuthDtos, TokenService, ClaimsPrincipalExtensions
    Abilities/          abilities, attributes, enum options, tags, move/copy, helpers
    Packages/           PackagesController, PackageDtos
    DefaultCharacters/  templates, their categories and abilities
    Characters/         characters, ability/attribute instances, CharacterResolution
    Community/          postings, versions, downloads, likes, collaborators, credits, comments, notifications (+ timers), profiles
    Moderation/         reports, appeals, suspensions, admin endpoints, ModerationService, the admin command
    Groups/             groups, members, player roles, invites and join codes (GroupAccess holds the shared logic)
    Common/             FieldValidation, DbErrors, EmailAddresses, ConflictResponse
tests/TTRPGMaker.Tests/     xunit unit tests (formula engine, resolution engine), no database
tests/TTRPGMaker.Api.Tests/ xunit API tests: the real API in memory against a test database
playground/Scratch/     throwaway console app
```

Entity classes: `AttributeDefinition` / `AttributeInstance` (NOT `Attribute`, which clashes with `System.Attribute`). Entities live in `src/TTRPGMaker.Domain/Entities/` (`User.cs`, `Package.cs`, `AbilityDefinitions.cs`, `DefaultCharacters.cs`, `Characters.cs`, `AbilityInstances.cs`, `Postings.cs` and so on). EF configs live in `src/TTRPGMaker.Data/Configurations/`, one `IEntityTypeConfiguration<T>` per entity, applied by `ApplyConfigurationsFromAssembly`.

## Core data model decisions

- **Definition vs Instance, copy-on-add.** `AbilityDefinition` / `AttributeDefinition` are templates. Adding an ability to a character creates an independent snapshot (`AbilityInstance` / `AttributeInstance`). Editing a definition never changes existing instances. `AbilityInstance.SourceId` is a soft reference back to its definition and the FK is **SetNull**. Deleting a single ability that characters use is still a 409, but deleting its package is allowed (the instances become standalone).
- **Categories are optional.** Characters and default characters can have zero categories, and an ability can be uncategorized (`CategoryId` null). `AbilityInstance` has a required `CharacterId` and a nullable `CategoryId`; `DefaultCharacterAbility` has a required `DefaultCharacterId` and a nullable `CategoryId`. Ordering is per group: each category, and the uncategorized abilities. Deleting a category cascades to the abilities/entries in it.
- **Default characters live in packages.** A package has one or more `DefaultCharacter` templates, each with categories and starting abilities. `DefaultCharacterAbility.AbilityId` is a **Cascade** FK: deleting an ability removes it from default characters.
- **Attribute types:** Number, String, Boolean, Enum. Enum options are separate tables (`EnumOptions` for definitions, `EnumInstanceOptions` for instances, which the character owner can edit independently).
- **Formulas can produce any of the four types.** A formula fully determines its attribute's value: no manual editing when one is present. `AttributeInstance.Value` holds the current value (user-edited, or the last computed result when a formula exists).
- **Character sharing:** `CharacterShare` join table, `View` / `Edit` permission. No endpoints, and none planned outside groups: inside groups, sharing is the per-character edit setting (groups phase 3).
- No PDF export planned.

### Ownership
- `OwnerId` is **required** on `Character`. On `Package` and `AbilityDefinition` it's nullable only for group content: `CK_Packages_Owner` (owner or group) and `CK_AbilityDefinitions_Owner` (owner or package); a group package whose owner deleted their account in an orphaned group keeps no owner. The old "ownerless frozen copy" design is gone: published content is a JSON snapshot on `PostingVersion`.
- `AbilityDefinition.AddedById` / `DefaultCharacter.AddedById` (SetNull): who created it. In a group package the ability's `OwnerId` is the package owner's (kept in step), and `AddedById` is whoever added it.
- Users are **hard-deleted** (`DELETE /api/users/me`).

## Packages and abilities: current product rules

- Package names are **unique per user**, case-sensitive like usernames. Unique index `(OwnerId, Name)`.
- Ability names are **unique within a package**: unique index `(PackageId, Name)`. Abilities with `PackageId == null` (the personal library) may share names.
- An ability is either in the personal library (`PackageId` null) or in exactly one package.
- Deleting a package **deletes its abilities** and default characters. Characters made from it, or holding copies of its abilities, keep everything: `Character.PackageId` and `AbilityInstance.SourceId` are SetNull. (This used to be a 409; it changed with groups phase 2, and download replace lost `PackageInUse` with it.)
- **Move** (`POST /api/abilities/{id}/move`, body `{ packageId }`, query `?replaceExisting=true` and `?defaultCharacters=Remove|ReplaceWithMoved`). `packageId: null` means the library.
  - Name clash in the target package: **409 `NameConflict`** with `conflictingAbilityId`. Retry with `?replaceExisting=true` to delete the clashing ability. That is blocked with 409 `AbilityInUse` if a character has it.
  - Default-character entries of the moved ability are removed when it leaves its package. Entries of a replaced ability are removed or re-pointed. If any are affected, the API returns **409 `UsedInDefaultCharacters`** with a list of usages until the request sends `?defaultCharacters=Remove` or `?defaultCharacters=ReplaceWithMoved`. The frontend shows the warning and the replace/remove/cancel choice.
- **Copy** (`POST /api/abilities/{id}/copy`, body `{ packageId }`, same query parameters as move). Copies attributes, enum options and tags.
  - The copy keeps the source's `OriginPostingId` (no lineage row: lineage is between postings now).
  - Same package (or library to library): the copy is named `"X Copy"`, then `"X Copy 2"`, `"X Copy 3"`... (`CopyNaming`).
  - Different package, no name clash: the name is unchanged.
  - Different package with a clash: the same `NameConflict` / `AbilityInUse` / `UsedInDefaultCharacters` flow as move, with `?replaceExisting=true` and `?defaultCharacters=...`.
- **Delete ability** (`DELETE /api/abilities/{id}`): 409 if characters have it. 409 `UsedInDefaultCharacters` if it is in default characters, unless `?removeFromDefaultCharacters=true`.
- 409 bodies for these flows use `ConflictResponse(Code, Message, ConflictingAbilityId?, Usages?)`, and the frontend branches on `Code`. Older ability-name conflicts return a plain string message.
- `POST /api/abilities` accepts an optional `packageId`. Renaming (PUT/PATCH) checks for a clash in the ability's package.

## API conventions (follow these in every new controller)

- **Everything is scoped to the current user** via `User.RequireUserId()` (reads the `sub` claim). Another user's resource is a 404, never a 403.
- **Conflict choices go in the query string, never the body.** When a request answers 409 asking what to do (`?replaceExisting=true`, `?defaultCharacters=...`, `?removeFromDefaultCharacters=true`, `?formulas=Rewrite|Keep`, `?onNameConflict=Replace|KeepBoth`), the client resends the same body with the choice as a query parameter.
- **PUT is a strict full replace.** Request records use `[property: JsonRequired]`, so a missing field is a 400 (null is fine for nullable fields). **PATCH** takes a `JsonElement` body parsed by `PatchBody`, which distinguishes an omitted field from an explicit null and rejects unknown fields.
- **Server-managed ordering.** `DisplayOrder` is never client-supplied. Create appends, delete renumbers to 1..n, and reordering is `PUT .../order` with `{ "ids": [...] }` (every id exactly once). Use `OrderingHelper`.
- **Validation:** `FieldValidation.CheckText<TEntity>(db, propertyName, value, displayName)` reads `HasMaxLength` from the EF model (so limits are defined only in the entity configuration), rejects `\0`, and counts runes. Return a 400 with a clear message.
- **No avoidable 500s.** Catch races: `DbErrors.IsUniqueViolation()` (23505) and `IsForeignKeyViolation()` (23503) on `DbUpdateException`, and `DbUpdateConcurrencyException`. Return 409, 404 or a no-op success as fits. Check preconditions up front for friendly messages, and catch the race too.
- **Case-insensitive uniqueness trick:** normalize values to lowercase in code, add a check constraint requiring lowercase, then use a plain unique index. Tags use `CK_Tags_Name_Lowercase`, emails use `CK_Users_Email_Lowercase`. Usernames stay case-sensitive.
- **Enums are stored as strings** and serialized as strings (`JsonStringEnumConverter` is registered via `AddControllers().AddJsonOptions`).
- `gen_random_uuid()` and `now()` are Postgres-side defaults. `IHasUpdatedAt` entities (`Package`, `AbilityDefinition`, `Character`) get `UpdatedAt` set in the `SaveChanges` override.
- **EF query gotcha:** do `OrderBy` / `Where` on the entity query *before* `Select` into a response record. Ordering on a constructed record cannot be translated (this broke `GET /api/packages` once). `PackagesController.ToResponses` shows the pattern.
- Multi-step writes that must be atomic use `_db.Database.BeginTransactionAsync()` (see the move and copy endpoints). A column default can't be read back before save: save first, then use the generated `Id`.
- Do not put secrets in code or chat.

## Auth (done and tested)

- Register and login (username or email) with BCrypt. Passwords are capped to bcrypt's 72-byte limit, and a login with no password is a clean 400.
- JWT access token valid 1 hour, `sub` = user id. **`options.MapInboundClaims = false;` is required** in `AddJwtBearer`, or `sub` gets remapped and `RequireUserId` fails with a 500.
- Refresh tokens are DB-backed (`RefreshToken` entity), stored as a SHA-256 hash, sent as an httpOnly cookie named `refreshToken`, **rotated on every refresh**. Lifetime is 1 day, or 30 days with remember-me.
- Emails are validated, lowercased and unique. Email confirmation by link is NOT implemented.
- **Account deletion:** `DELETE /api/users/me` with body `{ password }` (`Auth/UsersController.cs`). 400 if the password is missing, 401 if it's wrong. In one transaction it: decrements `LikeCount` on postings the user liked and deletes those likes, deletes their draft postings and pending versions, then passes their group packages (and the abilities in them) to each group's owner (after the group hand-over; none in an orphaned group), then deletes characters, packages and library abilities, then the user (cascading refresh tokens, shares, collaborator rows, notifications). It also decrements `LikeCount` on comments the user liked and deletes those likes. It clears the refresh cookie. Published postings stay (`PublisherId` SetNull), downloads stay (`PostingDownload.UserId` SetNull, so counts stay true), credits stay (no FK), and comments stay (`AuthorId` SetNull), all shown as a deleted user.
- `OnTokenValidated` in `Program.cs` rejects a token whose user no longer exists, so a deleted account's unexpired access token is a 401 at once (one primary-key lookup per authenticated request).

## Abilities, attributes, enums, tags (done and tested)

- `/api/abilities`: list (filters: search, package ids, unassigned only, tags with AND semantics), get, create, PUT, PATCH, delete. Search matches name or description, name matches first (ILike). The library is visible only to its owner.
- Attributes and enum options have separate RESTful endpoints (`AttributesController`, `EnumOptionsController`), with reorder endpoints.
- Tags: AO3-style free text, stored lowercase, join table `AbilityDefinitionTag`. Managed by `TagsController`.
- Formula syntax is validated when an attribute is saved (`FormulaValidator`).
- Attribute value rules (`AttributeValueRules`): Number defaults must be a plain number, normalized (`+5` and `5.0` become `5`), and blank becomes `"0"`. Boolean defaults are true/false in any casing, stored lowercase, and blank becomes `"false"`. Enum defaults must be one of the options, and the first option is the default. Formula attributes have no default. Changing an attribute's type away from Enum deletes its options, and enum options are rejected on non-Enum attributes. Attributes also have an optional description.

## Formula language (TTRPGMaker.Formulas, complete)

- Syntax: **every name is in square brackets**: `[Ability Name].[Attribute Name]`, and `this.[Attribute Name]` for the same ability (`this` stays a bare keyword; `[this].[X]` means an ability literally named "this"). Names may contain any characters; inside brackets `\]` and `\\` are escapes. Functions and keywords stay bare. An unbracketed `Strength.Score` is a syntax error with the hint "Did you mean [Strength].[Score]?". `AttributeReference.AbilityName` is null for `this`. References: `+ - * / %`, comparisons `== != > < >= <=`, `and` / `or` / `not`, string concat with `&` (kept apart from `+`), and `if <cond> then <expr> else <expr>` (nestable). No "set" keyword: the formula's result is the value.
- Functions: `floor`, `ceil`, `round`, `abs` (1 arg), `min`, `max` (2 args).
- Pipeline: `Lexer` -> `Parser` (recursive descent) -> `Evaluator` (returns a `FormulaValue`: Number, Text or Boolean).
- `Parser.MaxNestingDepth = 64` and `Parser.MaxTreeDepth = 128` guard against stack overflow (a 999-deep paren formula once crashed the process). Errors are `FormulaException` with a plain-English message and a position, including "did you mean" suggestions.
- `IFormulaContext` decouples the evaluator from the database. The `Evaluator` evaluates **one** formula from already-resolved inputs. It does not recurse into other attributes' formulas.
- `DependencyExtractor` returns every reference in a formula (ability name null for `this`).
- `FormulaRewriter` (token-level, so text literals are never touched): `FindReferences`, `ReferencesAbility`, `ReferencesAttribute`, `RenameAbility`, `RenameAttribute`, `QuoteName`.
- `Resolution/ResolutionEngine` is the database-free core of resolution: takes `ResolvableAbility`/`ResolvableAttribute`s, `BuildEdges()`, `ResolveAll()` (returns dependency edges), `ResolveDownstream(changedIds, edges)`. Tarjan SCC ordering, circular-reference errors, error propagation ("This uses [A].[x], which has an error."), canonical number formatting, value-length limit.

## Default characters (done and tested)

Code in `src/TTRPGMaker.Api/DefaultCharacters/`. Ownership is checked through the template's package.

- `/api/packages/{packageId}/default-characters`: list (summaries with counts), create, `PUT .../order`.
- `/api/default-characters/{id}`: GET returns the whole template (categories in order, each with its abilities, then `uncategorizedAbilities`), PUT, PATCH (name, description), DELETE (cascades to categories and entries; characters made from it keep everything via SetNull).
- `/api/default-characters/{id}/categories`: list, get, create, PUT (rename; no PATCH), `PUT .../order`, DELETE (removes its entries too).
- `/api/default-characters/{id}/abilities`: list, get, POST `{ abilityId, categoryId? }`, `POST .../{entryId}/move` `{ categoryId }` (null = uncategorized, appends), `PUT .../order` `{ categoryId, ids }` (one group), DELETE.
- Rules: template names unique per package, category names unique per template (both case-sensitive, unique indexes). An ability appears at most once per template (unique `(DefaultCharacterId, AbilityId)`, 409 `AlreadyInDefaultCharacter`) and must be in the template's package (400 otherwise).

## Characters and ability instances (done and tested)

Code in `src/TTRPGMaker.Api/Characters/`. Everything is scoped to the character's owner.

- `Character.PackageId` is nullable. A character is either created from a default-character template (`{ name, defaultCharacterId }`: sets `PackageId` and `DefaultCharacterId`, copies categories and snapshots every ability into its category/position) or standalone (`{ name }`, no package). Creating "from a package" always goes through a template. Character names don't have to be unique. Only the name is editable (PUT, no PATCH).
- **Any personal ability the user owns can be added to any of their characters.** Group abilities can't be added to characters, and characters can't be made from group templates, until groups phase 3.
- Ability names are unique per character (unique index `(CharacterId, Name)`), because formulas look abilities up by name. Adding an ability whose name is taken returns 409 `NameConflict` (with `conflictingAbilityId` = the existing instance) until the request is resent with `?onNameConflict=Replace` (delete the existing one; the new one takes its category and position) or `?onNameConflict=KeepBoth` (new one is named `"X (2)"`, `"X (3)"`... via `CopyNaming.UniqueNumberedName`). Renames that clash are a plain 409.
- Custom abilities (no `SourceId`) can be created directly on a character.
- Everything on an instance is editable: name, description, attributes (name, description, type, formula, shown-in-card; full CRUD + order) and enum options (CRUD + order). Attribute names are unique per ability instance.
- **Values:** plain attributes start at the definition's default (custom attributes at their type's blank: `"0"`, `"false"`, null, or the first enum option once one exists). Changing type or removing a formula resets the value to the blank; changing away from Enum deletes the options. Values change only through `PUT /api/attribute-instances/{id}/value` (see Resolution).
- Deleting a character category deletes the abilities in it. Category names are unique per character.
- Routes: `/api/characters` (list with `?packageId=`, create), `/api/characters/{id}` (GET whole sheet, PUT, DELETE), `/api/characters/{id}/categories` (list, get, create, PUT, order, delete), `/api/characters/{id}/abilities` (list, POST add, `PUT .../order` `{ categoryId, ids }`), `/api/ability-instances/{id}` (GET, PUT, PATCH, DELETE, `POST .../move` `{ categoryId }`), `/api/ability-instances/{id}/attributes` (list, get, create, PUT, PATCH, order, delete), `/api/attribute-instances/{id}/enum-options` (list, create, PUT, order, delete).

## Resolution service (done and tested)

`src/TTRPGMaker.Api/Characters/CharacterResolution.cs` (scoped service) wraps `ResolutionEngine`. Each run uses its own DbContext, a transaction and `SELECT ... FOR UPDATE` on the character row, retries up to 3 times on `DbUpdateException`, then throws `ResolutionConflictException` (`RecomputeAsync` logs and gives up; the value endpoint returns 409 `Changed`). Endpoints that recompute read their response fresh afterwards (`CharacterQueries.LoadAbilityResponse` / `LoadAttributeResponse`), since their own context holds stale values.

- `AttributeInstance.FormulaError` (nullable, max 2000): plain-English reason a formula has no value. When set, `Value` is null. The formula still saves and the request succeeds. Included in `AttributeInstanceResponse`.
- **Full recompute** (`RecomputeAsync`: rebuilds the character's `AttributeDependency` rows, recomputes every formula) after every structural change: character created from a template, ability instance added (any conflict choice), renamed or deleted, category deleted, attribute created, updated (PUT/PATCH) or deleted, enum option created, updated or deleted.
- **`PUT /api/attribute-instances/{id}/value`** `{ value }` (`AttributeValuesController`): validated like defaults (`AttributeValueRules.TryNormalizeValue`; Enum must be an existing option; 400 if no options), 400 on formula attributes. Recomputes only downstream via the stored dependency rows. Returns `[{ id, abilityInstanceId, value, formulaError }]` for every attribute whose value or error changed, the edited one always included.
- No evaluation on definitions or templates.

### Renames and formulas

- A rename that formulas reference returns **409 `UsedInFormulas`** (`ConflictResponse.FormulaUsages`: `abilityId, abilityName, attributeId, attributeName, formula`) unless the request has **`?formulas=Rewrite`** (rewrite them with `FormulaRewriter`; 400 if a rewritten formula would exceed the column) or **`?formulas=Keep`** (rename only). `FormulaReferenceChoice` / `FormulaRenames` in `Common/`. A query parameter, so the PUT body stays a pure replace.
- Applies to PUT/PATCH of ability instances and attribute instances (scope: every formula on the character), and of **package** ability definitions and definition attributes (scope: that package's formulas; attribute renames also match `this.[X]` in the same ability). **Library definitions (no package) never check or rewrite formulas.** Definition rewrites never touch characters (copy-on-add).
- `playground/Scratch` is currently a one-off converter from the old unbracketed syntax (dry run by default, `-- --apply` to write and recompute every character). The local DB had no formulas to convert.

## Community (done and tested, phases 1 and 2; phase 3 is Moderation below)

Code in `src/TTRPGMaker.Api/Community/`. Entities in `Domain/Entities/Postings.cs`, enums in `Domain/CommunityEnums.cs`, configs in `Data/Configurations/PostingConfigurations.cs`.

### Schema
- **`Posting`**: the stable listing (one table for all kinds). Fields: `Kind` (Ability/Package/Character), `PublisherId` (SetNull), `Status` (Draft/Active/Deleted/Removed), `Name` (copy of the latest version's item name; postings have no name of their own), optional listing `Description` (separate from the item's), cached `LikeCount` / `DownloadCount` (check constraints >= 0), `CreatedAt`, `PublishedAt`, `LastVersionAt`, `DeletedAt`.
- **`PostingVersion`**: `VersionNumber`, `Name`, `ReleaseNotes`, `Content` (jsonb snapshot, null once the posting is deleted), `RequiredPackagePostingId` + `PackageRequirement` (Warn/Require, characters only), `OriginPostingIds` (uuid[]: where the snapshotted content came from), `SourceId` (soft reference, no FK: the publisher's item the snapshot was taken from), `Checks` (jsonb `DraftChecks`: formula errors and outside references found when the snapshot was taken), `PublishedAt` (null = the pending draft; at most one per posting, partial unique index). **Versions can't be deleted.**
- Snapshot JSON shapes are records in `PostingSnapshots.cs` (`AbilitySnapshot`, `PackageSnapshot` with abilities + tags + default characters, `CharacterSnapshot` with categories, abilities and current values). Lists are in display order, and categories/entries refer to things by name.
- **`PostingLike`** (unique `(UserId, PostingId)`, Cascade on user) and **`PostingDownload`** (unique `(UserId, PostingId)`, first download only; `UserId` SetNull on user delete). Both are written with `INSERT ... ON CONFLICT DO NOTHING`, and the cached count changes only if a row was inserted. The rows are the truth, the counters are for sorting.
- **`PostingCollaborator`**: `(PostingId, UserId)` unique, `Status` Pending/Accepted/Declined.
- **`PostingCredit`**: `(PostingId, CreditedUserId, Role Publisher|Collaborator, ViaPostingId)`. `CreditedUserId` and `ViaPostingId` have **no FKs**. `ViaPostingId == PostingId` means the posting's own people; otherwise they came from an ancestor. Credits are **materialized at publish time**: own publisher + accepted collaborators + every credit row of every parent posting (parents' rows already include their ancestors). They only grow. A missing user means a deleted account; the API returns only `deletedUserCount` for those (user ids are never reused).
- **`PostingLineage`**: `(ChildPostingId, ParentPostingId)`, no FKs, written at publish from the version's `OriginPostingIds`.
- **`OriginPostingId`** (SetNull FK) on `Package`, `AbilityDefinition`, `Character`, `AbilityInstance`. Set on download, and carried along by ability copy and copy-on-add to characters (`CharacterQueries.Snapshot`).
- **`PostingTag`** (ability postings only, Restrict on tag; `TagsController` delete checks it). Initial tags come from the ability. They're editable on the posting (drafts included; later versions don't change them), and are what the downloaded ability gets.
- **Drafts.** Every posting and every new version starts as a draft (the pending `PostingVersion`) unless the request has `?publish=true`. A draft holds a snapshot taken when it was saved or last re-snapshotted, and what gets published is exactly that snapshot, not the item's current state. Saving never fails on formulas: the checks are stored on the draft and enforced on publish. Collaborators are invited when they're added to the draft and can see it; editing the draft doesn't reset their acceptance. Draft edits and publishing lock the draft row (`PostingPublishing.LockDraft`, `FOR UPDATE`).
- **`Notification`**: `UserId`, `Type` (CollaborationInvite/Accepted/Declined/CollaboratorLeft, always sent; PostingLiked/PostingDownloaded/PostingCommented/CommentLiked/CommentReplied, governed by settings), `PostingId` (Cascade; only drafts are ever hard-deleted), `CommentId` (your comment it's about, Cascade), `ReplyId` (the new comment, for a single PostingCommented/CommentReplied, Cascade), `ActorId` (SetNull; the latest person for a summary), `Count` (>= 1; more than 1 is a summary), `ReadAt`. Typed columns, and the frontend writes the text.
- **Published postings are never hard-deleted.** `DELETE` makes a tombstone (status Deleted, content cleared, tags, pending stuff, **all comments** and notification timers removed) so lineage and credits keep working. Only never-published drafts are really deleted. Exception: a posting that was ever reported or moderated keeps its content for admins (nobody else sees a deleted posting's content). Deleting also withdraws pending appeals of the posting and its comments. Removed postings can be deleted.
- **`Comment`**: `PostingId` (Cascade), `ParentId` (self, Cascade; null = top-level; nesting has no depth limit), `AuthorId` (SetNull: "Deleted user"), `Body` (plain text, max 5000, trimmed, not blank; null exactly when `DeletedAt` is set, `CK_Comments_Body`), cached `LikeCount` and `ReplyCount` (direct replies, placeholders included), `CreatedAt`, `EditedAt`, `DeletedAt`. `Posting` gained cached `CommentCount` (non-placeholder comments) and `CommentsEnabled` (default true).
  - Comments exist only on **Active postings with comments on**: turning comments off hides every comment (reads are empty/404, writes are refused). Drafts and deleted postings have none.
  - Deleting a comment with replies leaves a placeholder (no author, body or likes; its likes and timers are deleted). Without replies it's removed, and any placeholder above it left with no replies goes too, up the thread. Only the author edits or deletes; publishers can't delete others' comments. Admins don't delete comments, they remove them (see Moderation).
  - Write locking order (no deadlocks): the posting row `FOR UPDATE` first, then comment rows from child up. Likes lock only the comment.
- **`CommentLike`**: unique `(UserId, CommentId)`, both Cascade; written like posting likes.
- **Notification settings** on `User`: `PostNotifications` and `CommentNotifications` (`NotificationFrequency` Never/Sometimes/Often, stored as strings, default Sometimes) and `CollaborationNotifications` (default false: also hear about postings you're an accepted collaborator on, at your post frequency).
- **`NotificationTimer`** (`ActivityNotifications.cs`): one per (user, type, subject), unique on `(UserId, Type, SubjectId)` where `SubjectId` = `CommentId ?? PostingId`. Fields `PostingId`, `CommentId`, `WindowEndsAt`, `PendingActorIds` (uuid[], distinct people).
  - With no running window, activity is notified at once and starts a window (Sometimes 7 days, Often 1 day). During it, people are collected. At its end, a summary (`Count` = people, dated at the window end) is sent if anyone is pending and the next window starts; an empty window ends the timer, so the next activity is immediate again. Each type and subject has its own timer, and so does each recipient.
  - Comment replies: Sometimes notifies the first 5 replies by others at once (whoever sends them), then uses the timer; Often notifies every reply at once. Comment likes use the timer.
  - Posting events (like, first download, top-level comment) go to the publisher and to opted-in accepted collaborators. Replies go only to the parent comment's author; likes of a comment to its author. Your own actions never notify you.
  - `ActivityNotifier` (scoped) runs after the action commits, in its own scope/DbContext, and never throws. Summaries are sent by `NotificationSweeper` (hosted service, every minute) and when a user reads their notifications (`NotificationTimers.FlushDue`). Timers whose owner switched to Never or turned off collaboration notifications are dropped. Time comes from the injected `TimeProvider`.

### Endpoints
- `POST /api/postings` `{ kind, sourceId, description?, releaseNotes?, collaborators?: [usernames], requiredPackage?: { postingId, requirement } }` saves a draft posting (201, status Draft, version 1 pending, collaborators invited). `?publish=true` saves and publishes in one step with the publish checks; if any fails, nothing is saved (the transaction rolls back).
- `POST /api/postings/{id}/versions` `{ sourceId, releaseNotes?, collaborators?, requiredPackage? }` saves a version draft (invites listed collaborators who haven't accepted; accepted ones don't re-confirm). `?publish=true` as above. 409 `PendingVersionExists` while a draft exists.
- `GET /api/postings/{id}/draft` (publisher and collaborators): the draft with `content`, `sourceId`, `formulaErrors`, `externalReferences`. The pending version in `GET /api/postings/{id}` carries the same draft-only fields (null on published versions).
- `PUT /api/postings/{id}/draft` `{ sourceId, releaseNotes, requiredPackage }` (all required, null allowed) re-snapshots and re-checks. `PATCH /api/postings/{id}/draft` changes only the fields sent; only `sourceId` re-snapshots. A never-published posting's `Name` follows its draft. 409 `NothingToPublish` with no draft. Publisher only.
- `POST /api/postings/{id}/publish` publishes the draft. Checks, in order:
  - **400 `FormulaErrors`** (`PublishProblemResponse.FormulaErrors`). Definitions are evaluated with default values via `PublishChecks`. Characters use their stored `FormulaError`.
  - 409 `RequiredPackageUnavailable` if the required package posting was deleted.
  - 409 `CollaboratorsPending` (with list) until all accepted; declined ones must be removed.
  - **409 `ExternalReferences`** (formulas referencing abilities not included) until `?acknowledgeWarnings=true`. Errors that depend on an outside reference count as warnings, not errors.
  - 409 `NothingToPublish` with no draft.
- `DELETE /api/postings/{id}/draft` discards the draft (a never-published posting is deleted, otherwise only the pending version and uncredited collaborators go).
- `PATCH /api/postings/{id}` `{ description, commentsEnabled }`. `POST` / `DELETE /api/postings/{id}/tags/{tagId}` add or remove one tag (ability postings only; 204, idempotent; create the tag with `POST /api/tags` first). `DELETE /api/postings/{id}` (tombstone).
- Reads are **`[AllowAnonymous]`**: `GET /api/postings?kind=` (required; `search`, `tags` (AND), `sort=Likes|Downloads|Published|Alphabetical|Trending` default Likes, `direction=Asc|Desc` default Desc (Asc for Alphabetical, ignored by Trending), `page`, `pageSize` ≤ 100; returns `{ items, page, pageSize, totalCount }`). Trending = likes + downloads in the last 7 days (`PostingQueries.TrendingWindow`).
  - `GET /api/postings/{id}` (drafts only for publisher/collaborators; `pendingVersion` and non-accepted collaborators only for them).
  - `GET .../versions`, `GET .../versions/{n}` (with `content`), `GET .../credits` (`{ users: [{ userId, username, credits: [{ role, postingId, postingName, postingStatus }] }], deletedUserCount }`: own publisher, then own collaborators, then upstream by username), `GET .../lineage` (direct parents and children), `GET .../collaborators`.
  - `GET /api/profiles/{username}` (counts per kind) and `GET /api/profiles/{username}/postings`.
- `GET /api/users/me/postings` (all statuses, `?kind=&status=`), `GET /api/users/me/collaborations` (`?status=`).
- Collaborators:
  - `POST /api/postings/{id}/collaborators` `{ username }` (only while a draft exists).
  - `POST .../collaborators/me/accept` and `.../decline`.
  - `DELETE .../collaborators/{userId}`. You can always remove yourself, which also deletes your Collaborator credits via that posting everywhere and notifies the publisher. The publisher can only remove non-accepted collaborators (409 `CollaboratorAccepted`).
- `PUT` / `DELETE /api/postings/{id}/like` (idempotent, returns `{ liked, likeCount }`; own postings allowed).
- `POST /api/postings/{id}/download` `{ version?, packageId? }` (packageId for abilities: null = library). Returns 201 `{ kind, id, name, version, packageId }`.
  - Name clash (ability in the target package, or one of your packages): 409 `NameConflict` (`conflictingAbilityId` / `conflictingPackageId`) until `?onNameConflict=Replace` or `?onNameConflict=Rename&name=...`.
  - Replace uses `AbilityInUse` / `PackageInUse` / `UsedInDefaultCharacters` + `?defaultCharacters=`.
  - Characters with a required/recommended package: 409 `PackageRequired` / `PackageRecommended` (`postingId`) until `?requiredPackage=Download` (latest version, 409 `RequiredPackageNameConflict` → `?requiredPackageName=`), `?requiredPackageId=` (one of yours), or `?requiredPackage=Skip` (Warn only). The character gets `PackageId`, and its instances get `SourceId` = the package's same-named abilities. Then it's recomputed.
- Comments (`CommentsController`; reads `[AllowAnonymous]`, `likedByMe` null when signed out):
  - `GET /api/postings/{id}/comments` (top-level; `sort=Newest|Oldest|Likes` default Newest; `page`, `pageSize`), `GET /api/comments/{id}`, `GET /api/comments/{id}/replies` (direct replies, oldest first, paged). `CommentResponse`: `id, postingId, parentId, author, isDeleted, body, likeCount, replyCount, createdAt, editedAt, likedByMe`.
  - `POST /api/postings/{id}/comments` and `POST /api/comments/{id}/replies` `{ body }` (201). 409 `CommentsClosed` (posting not Active), `CommentsDisabled`, `CommentDeleted` (replying to a placeholder).
  - `PUT /api/comments/{id}` `{ body }` (author only, sets `editedAt`), `DELETE /api/comments/{id}` (author only).
  - `PUT` / `DELETE /api/comments/{id}/like` (idempotent, `{ liked, likeCount }`; 409 `CommentDeleted` on a placeholder).
- Notifications: `GET /api/notifications?unreadOnly=` (newest 200; `commentId`, `replyId`, `count`, for moderation `note`, `suspensionId`, `appealId`, and for groups `groupId`, `groupName`), `GET .../unread-count`, `POST .../{id}/read`, `POST .../read-all`, `DELETE .../{id}`. Polled; no push yet. Settings: `GET` / `PUT` (all three fields) / `PATCH /api/users/me/notification-settings` `{ postNotifications, commentNotifications, collaborationNotifications }`.

## Moderation (done and tested, community phase 3)

Code in `src/TTRPGMaker.Api/Moderation/`. Entities in `Domain/Entities/Moderation.cs`, enums in `Domain/ModerationEnums.cs`, configs in `Data/Configurations/ModerationConfigurations.cs`. Migration `Moderation`.

### Admins
- `User.IsAdmin`. **Only the developer makes admins**, from the command line (no endpoint): `dotnet run --project src/TTRPGMaker.Api -- admin grant USERNAME`, `... admin revoke USERNAME`, `... admin list` (`AdminCommand`, checked in `Program.cs` right after `builder.Build()`; it changes the configured database and exits without starting the server).
- `[AdminOnly]` (`ModerationService.cs`) is an authorization filter: non-admins get **403 `NotAdmin`**. Admins can't be suspended, and can report like anyone. Admins get no notifications; they read the queue.

### Schema
- **`Report`**: `ReporterId` (SetNull), `PostingId` (Restrict: the posting, or the posting a comment is on), `CommentId` (**no FK**: history outlives comment deletes), `ReportedUserId` (SetNull) + `ReportedUsername` snapshot, `Reason` (Spam/Harassment/HatefulOrExplicit/StolenContent/Username/Other), `Details` (max 1000; required for Other), `CommentBody` snapshot, `VersionNumber` (posting reports), `Status` (Open/ActionTaken/Dismissed), `ResolvedAt`, `ResolvedById`. Unique `(ReporterId, PostingId)` where `CommentId` is null and `(ReporterId, CommentId)` where not null: **one report per user per item, ever**. Withdrawing deletes the row (open only), so they can report again; once resolved they can't.
- **`Appeal`**: `UserId` (Cascade), either `PostingId` (+ `CommentId`, no FK) or `SuspensionId` (Cascade; `CK_Appeals_Subject`), `Text` (max 2000), `Status` (Pending/Approved/Denied/Withdrawn), `DecidedAt`, `DecidedById`, `DecisionNote`. One per suspension (unique index). One per **removal** of an item, checked in code (`CreatedAt >= RemovedAt`), so an item restored and removed again can be appealed again.
- **`Suspension`**: `UserId` (Cascade), `Kind` (Week/Permanent), `Reason`, `CreatedAt`, `EndsAt` (now + 7 days, or null), `CreatedById`, `LiftedAt`, `LiftedById`, `LiftNote`. Active = not lifted and not past `EndsAt` (`Suspensions.Active`, time from the injected `TimeProvider`).
- **`ModerationAction`**: the log of everything an admin did (`Type`: RemovePosting/RestorePosting/RemoveComment/RestoreComment/DismissReports/ResetUsername/Suspend/LiftSuspension/ApproveAppeal/DenyAppeal), with `AdminId`, `UserId`, `PostingId`, `CommentId` (no FK), `SuspensionId`, `AppealId`, `Note`, `Details` ("old -> new" username, suspension kind). Reports + appeals + actions are the history.
- `Posting` and `Comment` gained `RemovedAt`, `RemovalNote`, `RemovedBySuspensionId` (SetNull). A removed posting is status **Removed**; a removed comment has `RemovedAt` set (body kept; `RemovedAt` is kept on a posting after a restore, for history). `RemovedBySuspensionId` marks things removed only by a permanent suspension.
- `Notification` gained `Note`, `SuspensionId`, `AppealId` (Cascade). New types, always sent, no actor: ReportActionTaken, ReportDismissed, PostingRemoved, PostingRestored, CommentRemoved, CommentRestored, AppealApproved, AppealDenied, AccountSuspended, SuspensionLifted, UsernameReset. The frontend writes the wording.

### Rules
- **Reporting:** only live postings and live comments (on Active postings with comments on); not your own (400), not drafts (404), not deleted/removed (409 `NotReportable`), not twice (409 `AlreadyReported`). Suspended users can't report.
- **Removed postings:** hidden like a tombstone: out of browse and profiles, no likes, downloads or comments (comments are hidden, not deleted). Non-publishers see no **name**, description, tags or version content: the name could be what got it reported, so it's null everywhere it appears (posting, summaries, versions, required packages, credits, lineage, collaborations, notifications, "my reports"). `Viewer` (in `PostingQueries.cs`: `Hides`, `SeesContent`, `Viewer.Admin` for admin views) and `PostingQueries.NameFor` decide this; `WithPackage()` loads each version's posting for it. Admin endpoints show everything. The publisher still sees everything plus `removalNote` (also on their "my postings" summaries) but can't edit, version, publish, tag or invite (**409 `PostingRemoved`**); they can delete it or appeal.
- **Removed comments:** `isRemoved`, and to everyone but the author no author or body ("[removed by moderators]"); the author also sees `removalNote`. Thread stays intact. Removal takes it off `CommentCount`, restore puts it back. No likes, replies or edits (409 `CommentRemoved`); the author can delete it (then it isn't counted off twice, and its pending appeal is Withdrawn).
- **Resolving** an item (`.../resolve` `{ remove, resetUsername, suspend: null|Week|Permanent, note }`) closes **all** its open reports: ActionTaken if any action was taken, else Dismissed (logged as DismissReports), and each reporter is notified. With no action and no open reports: 409 `NothingToResolve`. Removing a deleted item: 409 `ItemGone`. Removing something already removed by a suspension makes it an individual removal.
- **Restore** (admin, or an approved appeal) makes the item live again and approves any pending appeal of it.
- **Suspensions** block: creating postings, versions, draft PUT/PATCH, publish, listing PATCH, tags, inviting collaborators, commenting, replying, editing comments, reporting (**403 `Suspended`**), and being added as a **new** collaborator (400; ones already on a posting stay). They don't block likes, downloads, deleting your own things, notifications, account/username changes or appeals. Postings where they're only a collaborator stay up.
  - A week suspension removes nothing. A permanent one removes all their Active postings and live comments, marked with `RemovedBySuspensionId`. Lifting it (by an admin, or an approved appeal) brings back exactly those; things removed individually stay removed. Things removed only by a suspension can't be appealed on their own (409 `NotAppealable`).
  - 409 `CantSuspend`: admins, deleted accounts, or already suspended (a permanent one replaces an active week, lifting the week).
- **Appeals:** owner only; 409 `NotAppealable` unless removed individually (or, for suspensions, active); 409 `AlreadyAppealed`. Approve restores/lifts; deny changes nothing and is final for that removal/suspension. 409 `AppealDecided` on a decided one. The user is notified either way (the approval notification replaces the restored/lifted one).
- **Usernames:** `PUT /api/users/me/username` `{ username }` any time (same rules as registering; 409 if taken). An admin reset gives `user-` + 8 random hex digits, notified with the note.
- **Deleted accounts:** reports from them stay (null reporter), and reports about their content stay. Their appeals and suspensions go with them (Cascade).
- Locking: the posting row `FOR UPDATE` first, then the comment (same order as comment writes). `ModerationService` does the steps (remove/restore/suspend/lift/reset/resolve), logs and notifies; controllers own the transaction.

### Endpoints
- Users: `POST /api/postings/{id}/reports`, `POST /api/comments/{id}/reports` `{ reason, details? }` (201), `GET /api/users/me/reports`, `DELETE /api/reports/{id}` (409 `ReportResolved`). `POST /api/postings/{id}/appeal`, `POST /api/comments/{id}/appeal`, `POST /api/suspensions/{id}/appeal` `{ text }`, `GET /api/users/me/appeals`, `GET /api/users/me/suspensions` (`isActive`, `canAppeal`). `PUT /api/users/me/username`.
- Admins (`/api/admin`):
  - `GET queue` (`?page=&pageSize=`): open reports grouped per posting or comment, most open reports first, then oldest. Each item: posting name/kind/status, comment body (current, or the latest reported copy), owner, `openReports`, `reasons` (counts), first/last reported.
  - `GET postings/{id}`, `GET comments/{id}` (works for deleted comments, from their reports): status, removal, latest version **with content** (even removed/kept-deleted), comment body, the item's `timeline` (Reported, Removed, Restored, ReportsDismissed, UsernameReset, Suspended, SuspensionLifted, AppealFiled/Approved/Denied/Withdrawn, oldest first), and `ownerHistory` (the owner's standing, below, without this item's own reports).
  - `GET users/{id}`: suspensions (and the active one), every report about their postings and comments (newest first), and their history (admin actions on them and suspension appeals).
  - `POST postings/{id}/resolve`, `POST comments/{id}/resolve`, `POST postings/{id}/restore`, `POST comments/{id}/restore` `{ note? }` (409 `NotRemoved`).
  - `POST users/{id}/suspensions` `{ kind, note? }` (201), `POST suspensions/{id}/lift` `{ note? }` (409 `NotActive`), `POST users/{id}/reset-username` `{ note? }`.
  - `GET appeals?status=` (default Pending, oldest first, paged), `GET appeals/{id}` (the appeal with the item view, or for a suspension the user view), `POST appeals/{id}/approve`, `POST appeals/{id}/deny` `{ note? }`.

## Groups (phases 1 and 2 of 5 done and tested: membership, group packages)

Code in `src/TTRPGMaker.Api/Groups/`. Entities in `Domain/Entities/Groups.cs`, enums in `Domain/GroupEnums.cs`, configs in `Data/Configurations/GroupConfigurations.cs`. Migration `Groups`.

Groups are **always private**: never listed, searched or reported. A group you aren't an active member of is a 404. Groups hold packages (phase 2, below) and will hold characters (not single abilities); phases 3 to 5 are in the NOT-done list.

### Schema
- **`Group`**: `Name` (max 100, not unique), `Description` (max 2000), `OwnerId` (SetNull; null = orphaned), `CreatedAt`, `OrphanedAt`.
- **`GroupMember`**: unique `(GroupId, UserId)`, `Status` Active/Left/Kicked (rows are kept, so rejoining restores the player role), `Role` Player/Gm, `PlayerRoleId` (SetNull; kept while a GM; null is read as the default role), `GmSince` (set exactly when `Role` is Gm, `CK_GroupMembers_GmSince`; decides inheritance), `JoinedAt` (last join), `LeftAt`, `KickedAt`.
- **`PlayerRole`**: `Name` (max 50, unique per group, case-sensitive), `IsDefault` (exactly one per group, partial unique index; created as "Player"; renameable, not deletable).
- **`GroupInvite`** (by username): `UserId`, `InvitedById` (SetNull), `Status` Pending/Accepted/Declined/Canceled, `CreatedAt`, `RespondedAt`. At most one pending per `(GroupId, UserId)`. These don't expire.
- **`GroupInviteCode`**: `Code` (10 characters from an unambiguous upper-case alphabet, unique; input is trimmed and upper-cased), `CreatedById`, `CreatedAt`, `ExpiresAt` (+24 hours). Multi-use. Revoking deletes the row. An invite link is the frontend URL with the code in it.
- `Notification.GroupId` (Cascade). Types GroupInvite, GroupKicked, GroupRoleChanged (Player/GM or player role), GroupOwnershipTransferred. Always sent; `actor` is the GM/owner who did it (null when inherited).
- Group timestamps come from the injected `TimeProvider` (code expiry is tested with `Factory.Clock.Advance`).

### Rules
- The creator is the owner and a GM; the group gets its default "Player" role.
- **Owner only:** Player <-> GM changes (not on themself: the owner is always a GM), transferring ownership, kicking GMs, deleting the group. Transfer: the old owner becomes a Player (with their kept player role), the new owner becomes a GM if they weren't.
- **Any GM:** renaming the group (PUT/PATCH), player roles (create, rename, delete; deleting moves its holders to the default role and notifies the active players), giving players a player role (409 `NotAPlayer` for GMs), invites and codes, kicking players.
- 403 `NotGm` / `NotOwner` (ConflictResponse body) when a member lacks the role. In an orphaned group, owner-only actions are always `NotOwner`.
- **Joining** (`GroupAccess.Join`): new members are Players with the default role. Rejoining after leaving or being kicked restores the membership row as a **Player** (a former GM is not a GM again) with their old player role. Joining cancels their other pending username invites to the group.
- **Kicking:** can't kick yourself (400, use leave) or the owner (409 `CantKickOwner`). Invites and codes created **before** the kick don't work for that user (409 `KickedSinceInvite`); new ones do. Leaving voluntarily doesn't invalidate anything.
- **Leaving:** anyone but the owner (409 `OwnerCantLeave`).
- **Account deletion** (`GroupAccess.HandOver` / `DeleteAbandoned`, called from `UsersController.Delete`): each group the user owns passes to the active GM with the earliest `GmSince` (notified), or is **orphaned** (`OwnerId` null, `OrphanedAt` set) if there's no other GM. An orphaned group works as before (`isOrphaned` in group responses and previews lets the frontend show the warning) but nobody can do owner things. An orphaned group with no active members left is deleted (checked on leave and on account deletion).
- Every membership/role write runs in a transaction and locks the group row first (`GroupAccess.Lock`, `FOR UPDATE`).
- Limits: 50 player roles, 20 unexpired codes per group.

### Endpoints
- `GET /api/groups` (yours, by name), `POST /api/groups` `{ name, description? }` (201), `GET` / `PUT` / `PATCH` / `DELETE /api/groups/{id}`, `POST /api/groups/{id}/transfer-ownership` `{ userId }`. `GroupResponse`: `id, name, description, owner, isOrphaned, orphanedAt, createdAt, memberCount, me { role, playerRole (null for GMs), isOwner, joinedAt }`.
- `GET /api/groups/{id}/members` (owner, then GMs by `gmSince`, then players by username), `GET .../members/{userId}`, `PUT .../members/{userId}/role` `{ role }`, `PUT .../members/{userId}/player-role` `{ playerRoleId }`, `DELETE .../members/{userId}` (kick), `DELETE .../members/me` (leave).
- `GET` / `POST /api/groups/{id}/player-roles` (`{ name }`), `GET` / `PUT` (`{ name }`) / `DELETE .../player-roles/{roleId}` (409 `DefaultRole`). Responses include `isDefault` and `playerCount`.
- Username invites: `GET` / `POST /api/groups/{id}/invites` (`{ username }`; 400 unknown user, 409 `AlreadyMember` / `AlreadyInvited`), `DELETE .../invites/{inviteId}` (cancel; removes the invite notification). `GET /api/users/me/group-invites` (pending, newest first), `GET /api/group-invites/{id}`, `POST /api/group-invites/{id}/accept` (returns the group; 409 `InviteClosed` / `KickedSinceInvite`), `POST .../decline` (409 `InviteClosed` unless pending or already declined).
- Codes: `GET` / `POST /api/groups/{id}/invite-codes` (unexpired, newest first; 201), `DELETE .../invite-codes/{codeId}` (revoke, idempotent). `GET /api/invite-codes/{code}` (any signed-in user: `{ code, group (preview), expiresAt, alreadyMember }`; 404 unknown/expired; 409 `KickedSinceInvite`), `POST /api/invite-codes/{code}/accept` (joins; already a member is fine). Declining a code needs no request.

### Phase 2: group packages and the Player Selection Pattern

Code in `Groups/GroupContentController.cs`, `Groups/Selections.cs` (the PSP), `Groups/ContentAccess.cs` (every access decision), `Packages/PackageQueries.cs`. Migration `GroupPackages`.

- **Schema.** `Package.GroupId` (Cascade: deleting a group deletes its packages). Package names are unique per user among personal packages (`IX_Packages_OwnerId_Name`, filtered `GroupId IS NULL`) and per group among group packages (`IX_Packages_GroupId_Name`). `PlayerSelection` (`GroupId`, `Kind`, at most one subject `PackageId` / `AbilityId` / `DefaultCharacterId` (`CK_PlayerSelections_Subject`), `Mode`, `NewPlayersRestricted`; unique per (group, kind) for rules and per (subject, kind) for items; all Cascade), `PlayerSelectionRole` and `PlayerSelectionPlayer` (`Restricted`).
- **The Player Selection Pattern.** `SelectionMode`: Nobody / AllPlayers / PlayerRoles (chosen roles; a member with no role counts as the default role) / Players (one row per player saying restricted or not; anyone without a row gets `NewPlayersRestricted`). "Restricted" means hidden for visibility kinds and not allowed for permission kinds. **GMs are never restricted.** With no row, a kind has its default: `AddPackages`, `AddPackageContent`, `ModifyPackageContent`, `DeletePackageContent` restrict all players; everything else (`ModifyOwnPackages`, `PackageVisibility`, `PackageUse`, `AbilityVisibility`, `DefaultCharacterVisibility`) nobody.
  - `PUT` takes `SelectionRequest { mode, playerRoleIds?, restrictedPlayerIds?, newPlayersRestricted? }` (strict replace). In Players mode a row is written for every current player (former members' rows are kept, so rejoiners keep their place). With `newPlayersRestricted` left out, it keeps its value, but turns on when the setting goes from restricting nobody to restricting someone, and starts on when everyone (or every new player) was restricted before. Other modes clear the player rows and the toggle.
  - Joining, becoming a Player again, and the old owner after a transfer get rows (`Selections.AddPlayer`) with the toggle's value; rejoiners keep their old rows.
  - Only GMs see and change settings. Every change runs in a transaction under the group lock.
- **Access** (`ContentAccess`, scoped; `PackageAccess` per package). Personal packages: only the owner. Group packages: active members, under these rules:
  - **Full access** (see everything, change everything): GMs, and a player who owns the package unless `ModifyOwnPackages` restricts them. A restricted owner is treated in every way as if someone else owned it (hidden things stay hidden from them, including the package itself).
  - Seeing: a hidden package, ability or default character is a **404** (never leaked: not listed, not counted in `abilityCount` / `defaultCharacterCount`, not in default characters, not in formula-usage or default-character-usage lists). Hiding is absolute, whatever the player's relationship to it. A hidden ability can be in a default character; those it's hidden from don't see the entry.
  - Changing: `AddPackageContent` (abilities and default characters), `ModifyPackageContent` (abilities, their attributes, enum options and tags; default characters, their categories and entries; reordering), `DeletePackageContent`. **Players can always change and delete what they added** (`AddedById`). Not allowed is **403 `NotAllowed`** (ConflictResponse body).
  - Package name and description: GMs only (the owner too only if they're a GM). Deleting a package: one owned by an active GM only by that GM; any other (a player's, or one whose owner left or is gone) by any GM or by its owner with full access.
  - `PackageUse` is stored now and enforced in phase 3 (characters).
- **Rules with hidden things involved.** A name clash with a hidden ability is 409 `NameConflict` **without** `conflictingAbilityId`, and can't be replaced. A rename that only hidden formulas use is rewritten without asking (`?formulas=Keep` still keeps them); otherwise the 409 lists only visible usages, and the choice applies to all. Reordering default characters (package list) or entries: send the ids you can see; hidden items keep their places (`OrderingHelper.TryReorderVisible`).
- **Group content stays in its group (until phase 5):** abilities move/copy only between packages of the same group (or among personal ones), else 400 (moving needs Delete at the source and Add at the target; copying needs Add; replacing needs Delete on the replaced one). Group abilities and packages can't be published (400, "doesn't exist"), group templates can't make characters and group abilities can't be added to characters (400). Downloading a community ability into a group package needs Add (owner = package owner, `addedById` = you). Package downloads, `requiredPackageId` and personal name checks only consider personal packages.
- **Account deletion:** after the group hand-over, the user's group packages (and the abilities in them) pass to each group's owner, or keep no owner in an orphaned group.
- **Responses.** `PackageResponse`: `id, name, description, createdAt, updatedAt, abilityCount, defaultCharacterCount, groupId, owner, access { canAddContent, canModifyAll, canDeleteAll, canRename, canDeletePackage, canManageSettings, canUse, seesHidden }` (counts are what you can see). `AbilityResponse` and default-character responses gained `addedById`.

#### Endpoints
- `GET /api/groups/{id}/packages` (the ones you can see, by name), `POST /api/groups/{id}/packages` `{ name, description? }` (201; GMs, or players `AddPackages` allows; 409 `NameConflict`). Everything else uses the normal package, ability and default-character routes. `GET /api/packages` lists **personal** packages only. `GET /api/abilities` without `packageIds` lists personal abilities only; pass a group package's id in `packageIds` to list what you can see in it.
- Rules: `GET /api/groups/{id}/rules` (GMs; all five), `GET .../rules/{rule}`, `PUT .../rules/{rule}` (`AddPackages`, `AddPackageContent`, `ModifyPackageContent`, `DeletePackageContent`, `ModifyOwnPackages`), `GET .../rules/me` (any member: what you're allowed, as booleans).
- Item settings (GMs, group content only; 400 for personal): `GET` / `PUT /api/packages/{id}/visibility`, `/api/packages/{id}/use`, `/api/abilities/{id}/visibility`, `/api/default-characters/{id}/visibility`. `SelectionResponse`: `mode, playerRoles, players [{ user, restricted }] (current players, Players mode), newPlayersRestricted`.

## What is NOT done (in rough build order)

1. **Groups, phases 3 to 5.** The developer answers each phase's open questions when it starts; ask before coding. Decided so far:
   - **Phase 3, group characters:** characters made from a group package's default characters reference that package (`PackageId`); enforce `PackageUse` (nobody can use what's hidden from them); characters from a template with hidden abilities get those instances hidden too (GMs see and can unhide an instance without changing the package); hidden instances, like blocked ones, are invisible to formulas; hiding an ability already on characters leaves those instances visible (a later refresh takes the hidden status from the definition). Character limit per player (None / n / unlimited, PSP, default unlimited; GMs unlimited); add custom abilities (PSP, default no; covers new abilities on a character, abilities from outside packages, and copying/moving characters in); toggles for players seeing other players' characters (names and list info) and full sheets; editing own attribute values (PSP, default yes); "only attribute values" (PSP); editing anything else on abilities and attributes (one PSP, default no); deleting abilities that came from the default character (PSP, default no; other abilities can always be deleted unless "only values" is on); GMs can hide their own characters (PSP; default hidden from all players); per-character "who else can edit" (PSP set by the character's owner, default nobody); GMs can edit and delete any character unless the owner-only **protection toggle** is on (then nobody, owner included, changes other users' characters; turning it off notifies everyone); a character's owner can transfer it to another member. Players who leave keep their characters and packages in the group (no access until they rejoin). When a user deletes their account, their group characters and packages pass to the group owner.
   - **Phase 4, blocked abilities:** when a package is deleted or a player loses permission to use it, ability instances from it become **blocked**: kept in a "Blocked" section of the sheet so a GM or a permission change can restore them, not editable at all (values included), and invisible to formulas (like ghosts: a formula referencing one sees nothing). GMs can unblock.
   - **Phase 5, later:** copy and move characters and packages into and out of groups (a package leaves only via its owner; hidden abilities and default characters don't copy; moving a character in needs the custom-abilities permission), refreshing/auto-updating ability instances from changed definitions (default auto-update, PSP), and showing chosen attribute values or text on characters in list views.
   - Deleting a group deletes all its characters and packages.
2. **Frontend** (React + Tailwind).
3. Email confirmation by link.
4. Search is plain ILike (no full-text/trigram yet).

## Migrations

```
dotnet ef migrations add <Name> --project src/TTRPGMaker.Data --startup-project src/TTRPGMaker.Api
dotnet ef database update --project src/TTRPGMaker.Data --startup-project src/TTRPGMaker.Api
```

When a new constraint could fail on existing rows, hand-edit the migration to add data-fixing `migrationBuilder.Sql(...)` at the top of `Up`. Migrations are applied through `GroupPackages`.

## Testing notes

- **Run everything with `dotnet test TTRPGMaker.sln`** (stop the running API first, or the build can't overwrite its DLLs).
- `tests/TTRPGMaker.Tests`: unit tests for the formula engine and resolution engine (lexer/parser, evaluator, dependency extractor, parser limits, bracket names, rewriter, resolution engine). No database.
- `tests/TTRPGMaker.Api.Tests`: API tests using `WebApplicationFactory<Program>` (`Program.cs` ends with `public partial class Program { }` for this).
  - `Infrastructure/ApiFactory`: runs the API in the Development environment, but swaps the DbContext to a **test database**. Its name is the dev connection string's database plus `_test`, or the full connection string in the `TTRPGMAKER_TEST_CONNECTION` environment variable. The name must end in `_test`, because every run **drops and re-migrates** it (`EnsureDeleted` + `Migrate`). The Postgres user needs CREATEDB, which the local one has.
  - `ApiClient` is one user (`NewUser()` registers a fresh one): `Get/Post/Put/Patch/Delete`, returning `ApiResponse` with `Expect(status)` (failures show the request and body), JSON access (`S`, `I`, `A`, `Names`, `Ordered()` for `"Name:displayOrder"`), `Code` for 409 codes, `RefreshCookie`. `NewClient(handleCookies: false)` plus `Cookie` replays cookies by hand.
  - `Factory.Clock` (`TestClock`) replaces the API's `TimeProvider`: real time plus an offset that `Advance()` moves forward, to make notification timers run out and group invite codes expire. Only notification and group code reads it.
  - Every test registers its own users, so tests don't share data. All test classes are in one xunit collection (they share the factory), and the project turns off parallel collections.
  - Files: `AuthTests` (register, login, refresh rotation, logout, account deletion), `DefaultCharacterTests`, `CharacterTests`, `ResolutionTests`, `AbilityTransferTests`, `CommunityTests`, `CommentTests` (comments, settings, notification timers), `ModerationTests` (reports, queue, removal/restore, appeals, suspensions, usernames; admins are made with `Factory.CreateDbContext()` setting `IsAdmin`), `GroupTests` (groups, invites and codes, kicks and rejoining, roles and player roles, ownership transfer, owner account deletion and orphaning), `GroupPackageTests` (group packages, rules, visibility and the new-players toggle, ModifyOwnPackages, package deletion and account hand-over, group content staying in its group, deleting a package characters use). `Factory.NewClient()` without registering is an anonymous client. Areas built before Claude Code (abilities, attributes, enum options, tags, packages) are only covered where later features touch them.
- New features get API tests in this project. Manual testing in Postman against `http://localhost:5063` still works: set the Body type to raw JSON, or you get a 415. The dev database must be migrated first.

## Original-handoff items that changed

- `AbilityDefinition.PackageId` delete behavior is now **Cascade** (was SetNull). Deleting a package deletes its abilities. To keep an ability, move it out first.
- `SourceId` soft references are **SetNull** again (they were Restrict between the original handoff and groups phase 2).
- Users are hard-deleted. Published content is a JSON snapshot on `PostingVersion` (the ownerless-copy design and the per-type posting, like and lineage tables were dropped in the `Community` migration).
- EF package versions were pinned to `8.0.10` earlier. That is fine now that restore works on the developer's machine.
