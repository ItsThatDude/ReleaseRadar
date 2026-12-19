# ReleaseRadar Agents

ReleaseRadar is a system for monitoring and tracking software releases from various sources. It consists of several key components that work together to watch for new releases and notify users.

## Core Components

### 1. Web Application (`ReleaseRadar.Web`)
- **Purpose**: The user interface for managing release watch configurations and viewing new versions
- **Technology**: ASP.NET Core Blazor Server
- **Functionality**:
  - Provides a web-based UI for managing release watches
  - Displays newly detected versions (releases and inventory)
  - Serves the JSON API under `/api` and the OpenAPI document at `/openapi/v1.json`
  - Allows users to configure release watch settings
  - Hosts the periodic scan loop (`ReleaseWatchWorker`, `InventoryWatchWorker`)

### 2. Worker Services (`ReleaseRadar.ReleaseSources.Worker`, `ReleaseRadar.InventorySources.Worker`)
- **Purpose**: The background services that perform release and inventory monitoring
- **Technology**: .NET Generic Host Worker
- **Functionality**:
  - Periodically check configured sources for new versions
  - Use dependency injection to load available release sources
  - Maintain state of previously detected versions
  - Run every 5 minutes by default (`ReleaseRadar:ScanIntervalMinutes`)
  - Standalone workers keep their watches in memory and seed them from the web API

### 3. Data Layer (`ReleaseRadar.Data.EntityFramework`)
- **Purpose**: Data persistence layer for release watch configurations and detected versions
- **Technology**: Entity Framework Core with PostgreSQL
- **Functionality**:
  - Stores release watch configurations
  - Tracks detected versions and prevents duplicate notifications
  - Provides repository patterns for data access
  - Enforces deduplication with unique indexes: `Releases (SourceId, Version)` and
    `InventoryVersions (SourceId, Name, Version)`

### 4. Shared Layer (`ReleaseRadar.Shared`)
- **Purpose**: View models and read services used by both the web app and the workers
- **Functionality**:
  - View models for the wire (`ReleaseEventView`, `InventoryVersionView`), the first carrying the `SourceType`
    of the watch that recorded the version, which is what lets the release feed show and be filtered by it
  - `Page` and `Page<T>` (`Page.cs`), one page of a version feed and where it sits in the whole: `Items`,
    `Take`, `Skip`, `Total`, `HasMore` on the wire as `{items,take,skip,total,hasMore}`; `HasPrevious`,
    `NextSkip`, `PreviousSkip` and `Range` are `[JsonIgnore]`, since the places a page can move to travel
    as `Link` headers instead
  - `FeedFilter` (`FeedFilter.cs`), the one way a page says which feed it is cut from: `WatchId` and `SourceType`,
    read off the query as `source=` and `type=` and written back as the same pair, so the UI's address and the
    `Link` headers name the page they are on
  - Feed services (`ReleaseFeedService`, `InventoryVersionFeedService`) that page and shape stored versions
  - `ScanSummary`, the outcome of one scan, including the release watches an inventory scan created and removed
  - `OciReleaseWatches`, which turns the images an inventory watch observes into `oci` release watches linked
    back to it, and answers the linked watches whose images it no longer observes
  - `SourceRegistration`, which registers every source implementation found in the loaded assemblies
  - `SourceParameterSchema`, which reads the parameters a source type declares, ordered the way a form
    should offer them, and `MissingRequired(type, parameters)`, which the watch endpoints use to answer a
    request that left one out
  - In-memory repositories used by the standalone workers

### 5. Sign-in (`ReleaseRadar.Web/Services/Auth`)
- **Purpose**: Decides who may change a watch, and who only reads
- **Technology**: ASP.NET Core's classic auth stack: a cookie session scheme plus one OAuth provider
- **Functionality**:
  - `AuthSettings.From(builder.Configuration)` binds the `Auth` section once at startup and is
    registered as a singleton: `SessionMinutes`, `CookieSecure`, `Accounts[] {SignIn,DisplayName,Password}`
    and `External {DisplayName,ClientId,ClientSecret,AuthorizationEndpoint,TokenEndpoint,
    UserInformationEndpoint,UsePkce,Scopes,IdClaimPath,DisplayNameClaimPath}`
  - `LocalAccounts` holds the local accounts and hashes a configured password at startup, logging the
    hash to paste back into the configuration; `Match` answers with an `Account {SignIn,DisplayName}` and
    never with the hash. A configured value is taken as a stored hash only when the hasher can read it, so
    `IsStoredHash` decides and a typed password is never mistaken for one because of a character it holds
  - `SignInPipeline` is the wiring in one place: `ConfigureAuthentication` (the session cookie scheme plus
    `ExternalSignin`), `UseSignIn` (`UseAuthentication`, then the guard, then `UseAntiforgery`) and
    `MapSignInEndpoints`. `Program.cs` and the web tests mount the same three calls
  - `ExternalSignin.Configure(auth, settings)` registers `AddOAuth` only when a client id is configured;
    the two claim paths are mapped onto the claims the session is built from. The scheme answers the callback
    path itself, so the flow is shaped through its events: `OnCreatingTicket` makes the user information call
    (`AddOAuth` does not read `UserInformationEndpoint` on its own), `OnTicketReceived` mints the session from
    the account the provider named, and `OnRemoteFailure` answers the 401 problem document. `MapAll()` clears
    the claim map, so it goes before the two `MapJsonKey` calls
  - `SignInGuard` is the middleware in front of `/configurations` and the check the API handlers use
  - `SignInEndpoints` is the sign-in page's plumbing: the password form, the provider challenge, its
    callback and signing out, plus the two problem answers the provider flow shares with the events

## Release Sources

The keys listed under each source are declared once, by a parameters class for that type
(`GitHubReleaseParameters`, `OciReleaseParameters`, `KubernetesInventoryParameters`, all in
`src/ReleaseRadar.Core/Sources/`). A source reads a watch through `ReadFrom(config.Parameters)` and the
web forms draw their fields from the same class through `SourceParameterSchema`, so a key's spelling
cannot drift between the two. `HttpReleaseSource` is abstract - no `http` watch can be registered - so
`http` has no class of its own.

### GitHub Release Source (`GitHubReleaseSource`)
- **Type**: `github`
- **Purpose**: Monitors GitHub repositories for new releases
- **Parameters**:
  - `owner`: GitHub username or organization
  - `repo`: Repository name
  - `version`: Version range to filter (e.g., "9.*.*")
  - `includePrerelease`: "true" or "false" to include pre-releases

### OCI Release Source (`OciReleaseSource`)
- **Type**: `oci`
- **Purpose**: Monitors OCI/Docker registries for new image tags
- **Parameters**:
  - `registry`: Registry URL (e.g., "registry-1.docker.io")
  - `image`: Image name (e.g., "library/nginx")
  - `version`: Version range to filter (e.g., "*.*")
  - `includePrerelease`: "true" or "false" to include pre-releases
  - `dateVersions`: "true" or "false" to have the registry say when each version was published - requests of
    their own per version, so the box is left off a new watch, and ticking it changes when those requests are made
    rather than whether a scan pays them (see below)

An `oci` watch carries no registry credentials, and `ghcr.io` and Docker Hub will not answer the tag list of
an image anyone may pull until that request carries a token. They say so with a `401` and a
`WWW-Authenticate: Bearer realm="...",service="...",scope="..."` challenge, which `OciReleaseSource.TagsAsync`
answers itself: `OciRegistryChallenge.From(response)` reads it and answers the request to fetch that token
from the `realm`, with the challenge's own `service` and `scope` as its query, escaped; the tag list is then
asked for once more carrying it as `Authorization: Bearer`. `OciTokenResponse` reads the value back under
either spelling a registry uses, `token` or `access_token`. No token is kept between scans, a registry that
answers the first request is still asked once, and a challenge that is not a Bearer one - or a `401` still
unanswered after the token was fetched - is left to throw, naming the status the registry gave.

A tag list answers with names alone, and never with when the image behind a name was built. Reading that back is
what a dated watch wants, and it is never the work of the scan that reported the version: the dating pass asks
every version the queue holds of the registry once more as a manifest (`GET /v2/<image>/manifests/<tag>`, asked
with the media types a manifest comes in, since a registry picks which manifest to hand out of that header and
`*/*` picks none) and `OciManifest` reads `org.opencontainers.image.created` out of its `annotations` for
`Release.PublishedAt`. Writing that annotation is a builder's choice rather than something a registry adds, and
most write nothing at all; and a multi-platform image - the majority for any popular image - is answered as an
index of platforms, which says nothing about when its platforms were built. So an answer carrying no date sends
the search one level down, into one of the platforms the index names by digest: its own annotations first, and if
not there its config blob (`GET /v2/<image>/blobs/<digest>`), where almost every build writes its `created`. One
level and one platform, because each of these is a request of its own for every version a pass gets to ask about.
`OciCreated` reads the date from either place and answers nothing for a value that is not an
instant, or for the epoch a build pinned for reproducibility writes instead of the clock it ran at
(`0001-01-01T00:00:00Z`). The manifest, the platform's manifest and the blob all travel with the token the tag
exchange fetched, which covers them: the `pull` scope a tag list is answered with already includes reading that
image's manifests and pulling its config, so no token is fetched again - and that token is carried rather than
restarted, since what a repository's tag list turned out to want, including wanting nothing, is remembered for
the life of the process, which is what lets a pass that reads only manifests and blobs travel with it. A date is
read once per content rather than
once per scan: `OciReleaseSource` keeps a `(repository, Docker-Content-Digest) -> created` cache, keyed on a digest
because a digest names content that cannot change underneath it, and remembers a version the registry gives no date
for against the same key - a `null` there, which is what leaves a version the queue asks about again a single manifest
request rather than the whole tree below it. A refusal is not remembered, since it says nothing about the content.

Whether a watch asks for any of that is its own setting: `dateVersions` (`OciReleaseParameters.DateVersionsKey`), a
`Boolean` parameter whose form field starts unticked. Off, the scan asks a tag list and nothing else and its
versions carry the moment the scan saw them as an answered date, which is what keeps them out of the queue below;
on, the scan asks exactly the same one request and its versions carry no date at all. A watch carrying no such
key at all is dated, because
`ParameterText.IsEnabled(parameters, key, whenUnset: true)` answers that key's absence as on - which is what keeps a
watch written before the setting existed, and lets `OciReleaseWatches` write the key explicitly onto the watches an
inventory scan makes.

Dating never happens inside the pass that reports a version, at all: a scan of a dated watch asks for no date,
reports the versions its tag list named carrying none, and every one of them goes into the queue `ReleaseScanService`
owns, which drains it after the scan has reported and saved - `VersionDatingQueue.BatchSize` versions per ask,
repeating that inside one pass until the queue is empty or a batch answers nothing. `DateUndatedVersionsAsync`
runs detached
from the scan, one pass at a time (`_dating`), in scopes of its own, re-reading each queued watch from the store so a
watch edited or deleted since it queued is `Forget`ten rather than asked about, grouping its versions by the watch
and image they came from, and writing each date back with `IReleaseWatchRepository.UpdateEventAsync`, which moves
`PublishedAt` and nothing else. `IVersionDater.DateVersionsAsync` answers a version it did not get an answer for by
leaving it out of its dictionary, which is what a `Requeue` (attempts spent) turns on; `MaxAttempts` bounds how
often one queue will ask about the same version before giving up on it.

### HTTP Release Source (`HttpReleaseSource`)
- **Type**: `http`
- **Purpose**: Monitors HTTP endpoints for releases
- **Parameters**:
  - `url`: HTTP endpoint URL to check for releases
  - `version`: Version range to filter (e.g., "*.*")
  - `includePrerelease`: "true" or "false" to include pre-releases

### Kubernetes Inventory Source (`KubernetesInventorySource`)
- **Type**: `kubernetes`
- **Purpose**: Monitors Kubernetes cluster for currently running images (inventory)
- **Parameters**:
  - `kubeconfig`: Path to kubeconfig file (optional, uses in-cluster config if not specified)
  - `context`: Kubernetes context to use (optional)
  - `namespace`: Comma-separated Kubernetes namespaces to check (default: "default"); empty checks every namespace
  - `includePrerelease`: "true" or "false" to include pre-releases
  - `createReleaseWatches`: "true" or "false"; every image the watch observes becomes an `oci` release
    watch, linked back to the inventory watch that made it (see `OciReleaseWatches`)
  - `keepReleaseWatches`: "true" or "false"; ticked, the release watches an inventory watch made stay when
    the images they were made for are no longer observed; left off, they go with their images

## Core Interfaces and Classes

### `IReleaseSource`
- **Purpose**: Interface for all release monitoring sources
- **Methods**:
  - `string Type`: Unique identifier for the source type
  - `Task<IReadOnlyList<Release>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token)`: Check for new releases

### `IVersionDater`
- **Purpose**: The half of a release source that a queued version asks of it, rather than the scan that found it
  (`OciReleaseSource` is the one implementation; a source that does not implement it is never asked, and the versions
  of its watches are never queued)
- **Methods**:
  - `bool DatesVersions(ReleaseWatchConfiguration config)`: Whether this watch asks for dates at all, read from
    its own parameters every time, so the queue answers an edit the moment the next pass runs
  - `Task<Dictionary<string, DateTimeOffset?>> DateVersionsAsync(ReleaseWatchConfiguration config, IReadOnlyList<string> versions, CancellationToken token)`: The date of each named version. A version absent from the answer was not
    answered for and goes back to the queue; a `null` value is a registry that publishes no date for it, which settles
    it without writing anything

### `IInventorySource`
- **Purpose**: Interface for inventory monitoring sources
- **Methods**:
  - `string Type`: Unique identifier for the source type
  - `Task<IReadOnlyList<InventoryVersion>> GetInventoryAsync(InventoryWatchConfiguration config, CancellationToken token)`

### `ReleaseWatchConfiguration` / `InventoryWatchConfiguration`
- **Purpose**: Configuration for a specific release or inventory watch
- **Properties**:
  - `Name`: Friendly name for the watch
  - `Type`: Source type (e.g., "github", "oci", "http", "kubernetes")
  - `Parameters`: Key-value pairs for source-specific configuration
  - `CreatedByInventoryWatchId`: on a release watch only, the key of the inventory watch whose scan created
    this one, empty for a watch someone made; it is not part of a create or update body, so an edit cannot
    set or clear it

### Parameter declarations (`ReleaseRadar.Core/Sources/Parameters`)
- **`SourceParametersAttribute`**: on a class; says which source `Type` its properties describe
- **`SourceParameterAttribute`**: on a property of that class; `Key`, `Label`, `Kind`, `Required`,
  `Default`, `Hint`, `Help`, `Order`. What is left unset is answered from the property: the camel-cased
  name as the key, that name read as words as the label, `Text` as the kind, and required
- **`ParameterKind`**: `Text`, `Url` or `Boolean` - the control a form draws for the value
- **`SourceParameterDescriptor`**: one parameter read off those attributes, what a form binds against
- **`ParameterText`**: `IsEnabled(string?)` for reading a flag ("true") and `Of(bool)` for writing one
- **`SourceParameterSchema`** (in `ReleaseRadar.Shared`): `ForType(type)` finds the class marked with that
  type name across the loaded assemblies, the way `SourceRegistration` finds the sources, and answers an
  unknown or empty type with no parameters; `MissingRequired` names the keys a watch left out
- Every parameter class also has `ReadFrom(Dictionary<string, string>)` and a `const` key per parameter,
  which is what its source and `OciReleaseWatches` read by

### `Release`
- **Purpose**: Represents a detected release version
- **Properties**:
  - `Version`: Version string
  - `PublishedAt`: Date/time the release was published, and nullable: what the source says where it has an
    answer, and nothing at all for the versions of a watch whose dates are still owed to the queue
  - `DetectedAt`: When this watch first detected the version
  - `Url`: URL to the release details
  - `SourceId`: ID of the watch configuration that detected this release

### `InventoryVersion`
- **Purpose**: Represents one observed inventory entry
- **Properties**:
  - `Name`: Image or component name (e.g., `nginx`, `registry:5000/redis`)
  - `Version`: Version in use
  - `DetectedAt`: When the entry was first observed for that watch
  - `SourceId`: ID of the watch configuration that observed it

### `IReleaseWatchRepository`
- **Methods**:
  - `Task<List<ReleaseWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)`: Get all release watch configurations
  - `Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)`: Check if a version is new for that watch
  - `Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken)`: Save a detected release
  - `Task<bool> UpdateEventAsync(Guid id, Release ev, CancellationToken stoppingToken)`: Write the published date a
    dating pass read onto the row the scan saved, and nothing else: `DetectedAt` stays the moment the watch first saw
    the version, so a backfilled date cannot make it new again. Answers `false` for a version the watch no
    longer records
  - `Task<List<Release>> GetEventsAsync(Guid? watchId, string? sourceType, int take, int skip, CancellationToken stoppingToken)`:
    Read one feed of stored versions, newest published first: narrowed to one watch, to the watches of one source
    type, to the versions no watch answers a type for (a blank `sourceType`), to both at once, or to neither. The
    take and the skip are positions inside that filtered feed, which is why the filter belongs to this question
    rather than being applied to the rows afterwards
  - `Task<int> CountEventsAsync(Guid? watchId, string? sourceType, CancellationToken stoppingToken)`: How big the
    filtered feed is that a page was cut from, which is what tells a page whether to ask again
  - `Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)`: Discard the versions recorded for a watch

### `IInventoryWatchRepository`
- **Methods**:
  - `Task<List<InventoryWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)`
  - `Task<bool> IsNewVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)`: Matches on image name *and* version
  - `Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)`
  - `Task<List<InventoryVersion>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken)`
  - `Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken)`
  - `Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)`

### Feed services
- `ReleaseFeedService`: `GetRecentAsync`, `GetLatestAsync`, `GetLatestPerWatchAsync` (returns `ReleaseEventView`s),
  each taking a `FeedFilter` - the one way a page says which feed it is cut from: `WatchId` and `SourceType`, with
  `Empty`, `WithoutSource` (a source type of nothing at all, the versions no watch answers one for), `From(type,
  source)` for the two pairs read off a query, `Narrows`, and `Query` for the `type=&source=` spelling an address
  uses, which is the spelling the `Link` headers and the page's own location bar use
- `InventoryVersionFeedService`: `GetRecentAsync`, `GetCurrentAsync` (returns `InventoryVersionView`s), unfiltered:
  an inventory feed is still ordered by `DetectedAt` and has no source type to filter by
- The paged reads are `GetRecentPageAsync`, `GetLatestPerWatchPageAsync` and `GetCurrentPageAsync`, and they
  answer a `Page<T>`: the `take` and `skip` come back as the ones the feed used, and `Total` is the size of
  the whole feed - the whole feed the filter leaves behind it, which is why the filter is asked of the store
- A feed that answers one row per watch - `GetLatestPerWatch*`, `GetCurrent*` - reads everything first
  (take `0`) and slices the grouped rows afterwards: handing the skip to the store would skip recorded
  versions rather than the rows that answer has. A store-backed feed counts, then pages
- Both open their own `IServiceScope`, clamp `take`, and join in the watch's name and source type from its
  `SourceId`, so EF entities never reach the UI or the API. A version whose watch row is gone keeps its `SourceId`
  and answers nothing for the two facts that watch used to carry, which is the only way a row shows no type

## API and UI

The endpoints are typed-`Results` route groups: `ReleaseApi.AddReleaseApi(api)` and
`InventoryApi.AddInventoryApi(api)` in `src/ReleaseRadar.Web/Api/Endpoints/`. `api` is
`app.MapGroup("/api")`, and the groups inside are `sources/releases`, `sources/inventory`,
`releases` and `inventory/versions`. Route parameters are written `{watchId:guid}`.

Release routes: `GET|POST /api/sources/releases`, `GET|PUT|DELETE /api/sources/releases/{watchId}`,
`GET /api/sources/releases/types`, `POST /api/releases/scan[/{watchId}]`,
`GET /api/releases[?take=&skip=&type=&source=]`, `GET /api/releases/latest[?type=&source=]`,
`GET /api/releases/{watchId}[/latest]`.

Inventory routes mirror those under `/api/sources/inventory` and `/api/inventory/versions`,
including `GET /api/inventory/versions/current`.

The version feeds are paged and the release feed is filtered: `?take=&skip=` asks for a page and `?type=&source=`
for the feed it is cut from, and the answer is a `Page<T>` - `{items,take,skip,total,hasMore}` - rather than a
bare list, because "the newest 50" is not a page anyone can come back from. A `take` left out or beyond the feed's
cap is answered with the page size that feed uses, never a `400`, and a `skip` past the end of a feed that has
shrunk lands on the last row still there. `PagedResponses.WriteLinkHeaders`
(`Api/Endpoints/PagedResponses.cs`) sends those numbers as `Link` headers with `rel="next"` and `rel="prev"` -
and the filter in their query, so a client that does not read the body stays inside a filtered feed as it walks
it; it is called from the handlers, not from a middleware, and only when there is a page to point at.

Pages: `/configurations` (watches plus edit/delete), the create and edit forms under
`/configurations/releases` and `/configurations/inventory`, `/releases` and `/inventory/versions`
(new versions, with a "Scan now" button) and `/signin`. Pages talk to the injected services
(`IConfigurationService`, `ReleaseFeedService`, `InventoryScanService`) rather than issuing
HTTP requests against themselves.

`/releases` and `/inventory/versions` page the feed they show with the `Pager` component
(`Components/Pager.razor`): it draws `Page.Range` - "Showing 51-100 of 123" - and a control for each
direction the page says it can go, and the page's own `NextSkip` / `PreviousSkip` are what the click
handlers move by. Those numbers travel in the address (`/releases?take=25&skip=50`, built by
`QueryValues.PageUri`), which is the spelling the `Link` headers use, so a bookmarked page, a `curl`
call and what the browser shows are the same page. The page is loaded from `Navigation.Uri` and reloaded
by the handlers themselves: a same-route `NavigateTo` keeps the Blazor page instance alive, so
`OnInitializedAsync` does not run again. A "Scan now" keeps the reader where they were rather than
throwing them back to the first page.

`/releases` also offers two `<select>` filters over the feed, bound by `@bind` + `@bind:after` to the page's
own fields: one source, by the id that watch is addressed by everywhere else, and one source type. The types
offered are `GET /api/sources/releases/types` - everything this application can handle - plus any type a
configured watch carries besides them, since a watch whose source is not in this build still recorded versions
under that type and the feed's Type column shows it. The last option is "No source type", which the page turns
into a bare `type=` in the address and `FeedFilter.WithoutSource` in the store: a `<select>` cannot carry a
value of nothing at all, and a blank type is a filter rather than the absence of one. A filter is part of the
address of a page, so it survives next/prev, a refresh, and a "Scan now".

A watch form offers one field per parameter `SourceParameterSchema.ForType(type)` answers for, drawn by
the `ParameterInput` component (`Components/ParameterInput.razor`): a text box, a URL box or a tick
box, prefilled with the parameter's `Default`, labelled from its `Label`, with `Hint` in the box and
`Help` under it. The form keeps its own dictionary of the values, seeds a key for every field it shows,
leaves a key the type says nothing about in that dictionary untouched, and writes a ticked flag as
"true".

Sign-in routes live outside `/api`: `/signin` (the page), `POST /signin/password`,
`GET /signin/external` (starts the provider flow) and its callback `/signin/external/callback`,
plus `GET /signin/signout`. The callback path is the URL to register with the provider.

Reading is open: every `GET` under `/api`, `/releases`, `/inventory/versions` and
`/api/sources/*/types`. Changing a watch and asking for a scan check the session in the handler
(`SignInGuard.IsSignedIn`, then `SignInGuard.NotSignedIn()`) and answer `401` with a problem document;
the pages are guarded by the `SignInGuard.RequireSignIn` middleware, which redirects a browser to
`/signin?return=...` instead. Do not gate them with `.RequireAuthorization()`: the check the handlers
make and the middleware make have to agree. The `Scan now` button on the read pages calls the scan service
in-process, so a reader can nudge a scan - harmless, since the periodic loop runs on its interval anyway.

## Architecture

The system follows a plugin-based architecture where:
1. `SourceRegistration` (in `ReleaseRadar.Shared`) discovers `IReleaseSource` and `IInventorySource` implementations across the loaded assemblies - the implementations live in `ReleaseRadar.Core`, so searching the entry assembly alone registers nothing
2. Each watch configuration specifies a source type
3. When a scan runs, each configured watch is checked using the appropriate source
4. New versions are stored in the repository to avoid duplicate notifications; unique index violations are swallowed as "already known"
5. The Web application provides a UI to manage configurations and view results

The system is designed to be extensible - new source types can be added by implementing the
`IReleaseSource` or `IInventorySource` interface; nothing else has to be registered.

## Conventions to keep

- "New" is reported by `DetectedAt`, the one fact about a stored version that is never missing - it is what
  `IsNewAsync` decides with, what "Scan now" counts, and what a stand-alone worker's log line names - while the
  release feed places its rows by `PublishedAt`, newest first, with `DetectedAt` breaking the tie. A version
  nothing has dated is placed at its `DetectedAt`, the earliest it can have been published, and that key is never
  stored or shown as a date: `PublishedAt` belongs to the source, can be much older, and can stay absent, so it is
  never invented (`v10` would sort before `v2`, which is why version strings are never sorted). An inventory feed
  has no published date to order by and stays on `DetectedAt`.
- A recorded version carries no source type of its own: the watch that recorded it has one, so `FeedFilter` says
  both halves of "which feed is this page cut from" (`watchId`, `sourceType`) and the stores answer them before
  they cut the page - a filter applied after the cut loses rows the page was promised. `ReleaseEventView.SourceType`
  is the watch's `Type` kept literally, even for a type this build has no source for, and empty only when the watch
  row is gone. `?type=` - a pair that is there and empty - is the feed of exactly those rows, and is a filter, not
  the absence of one; `type` and `source` are the query names the address, the `Link` headers and the page share.
- A `version` range is asked about the tag a source found, never parsed out of it:
  `TagRange.Satisfies(range, tag, includePrerelease)` reads a tag as loosely as the range allows, so a
  registry's `latest` or `1-alpine` - or a repository tagged `latest` - is out of the range rather than an
  exception that skips the whole watch. Throwing still belongs to a source that cannot reach its registry.
- EF entities are never returned from a controller or page: use the view models.
- Deleting a watch deletes the versions recorded for it.
- `ReleaseScanService` / `InventoryScanService` are shared by the periodic loop and the "scan now"
  endpoints and are serialized with a `SemaphoreSlim`; each scan opens its own scope. `ReleaseScanService` also
  owns the `VersionDatingQueue` of versions whose dates its scans did not wait for, and drains it after the scan
  rather than inside it - in scopes of its own, one pass at a time - which is why the queue lives with the stored
  versions instead of inside a source: a source holds no repository, and the EF one is scoped to a scan.
- The web app uses the Entity Framework repositories; the standalone workers use the in-memory ones.
- An inventory watch that sets `createReleaseWatches` gets an `oci` release watch per image it observes,
  created by `InventoryScanService` through `OciReleaseWatches`. They are created, never updated: the created
  watch is edited and deleted like any other, and an image some watch already tracks (matched on
  `registry` + `image`, not on the watch's name) is skipped. A watch a scan made carries
  `CreatedByInventoryWatchId`, and that link is what lets a later scan remove the watch of an image the
  cluster stopped running - with the versions recorded for it, as always. `OciReleaseWatches.NoLongerObserved`
  answers only for a watch linked to that inventory watch and still of type `oci` with a readable
  `registry` + `image`, and only while the watch still asks for release watches: set
  `keepReleaseWatches` to `true` to keep them instead. A hand-written watch, one another inventory watch
  made, one since edited into something else, and one whose inventory watch has itself been deleted are
  nobody's to remove. The two counts land in `ScanSummary.CreatedWatches` / `RemovedWatches`; the
  standalone inventory worker has no release watch repository, so there neither half happens beyond a line
  in the log.
- `CreatedByInventoryWatchId` is a column, not a key in `Parameters`, because a form or a `PUT` body only
  ever replaces `Name`/`Type`/`Parameters`; the watch forms, the required-check and `WatchView` all follow
  from the parameter class, so a new inventory setting belongs in `KubernetesInventoryParameters` and needs
  no UI work. A new property on an entity means a new migration: run `dotnet ef migrations add <name>` from
  `src/ReleaseRadar.Data.EntityFramework` (`dotnet ef` lives in `~/.dotnet/tools`), which regenerates
  `ReleaseRadarDbContextModelSnapshot.cs` - never edit that snapshot by hand, or the next
  `migrations add` diffs against a model that already has the change and writes an empty migration.
- `CreateAsync` in every repository mints a `Guid` for a watch that arrives without one (the same
  `Id == Guid.Empty` check `SaveEventAsync` makes for an event). Callers - a watch form, a scan, a
  seeded worker - never bring a key, and the key is what every later call addresses the watch by.
- A source type's parameters are declared once, in a parameters class marked
  `SourceParameters(<TypeName>)` with one attributed property per parameter, and the source reads a watch
  through that class's `ReadFrom(config.Parameters)`. Adding a source means writing its parameter class:
  the forms, the required-check and the flag reading all follow from it, and the shared test
  `Every_source_this_application_can_register_declares_its_parameters` fails if a registered type has none.
- A flag stays the text `"true"` / `"false"` in a watch's parameters, which is a `bool` only inside a
  parameter class: read it with `ParameterText.IsEnabled` and write it with `ParameterText.Of`. The wire shape
  of `Parameters` is a `Dictionary<string, string>` and is not changed by this. What a key left out of that
  dictionary means is a third thing, and says so itself: `dateVersions` is a form field whose `Default` is
  `"false"` and a key a scan reads as on while it is absent, since a watch written before the setting existed
  - and a watch an inventory scan made, which writes it explicitly either way - must not have its dating
  switched off under it.
- A parameter naming several values stays one string for the same reason: the value is one delimited string
  on the wire and a list only inside the parameter class, split and joined by `ParameterValues` (`Kubernetes
  InventoryParameters.Namespaces` reads `namespace` this way, dropping the empty entries a typed list leaves
  behind). Declaring that property as a list of strings is what `SourceParameterSchema` answers as
  `IsMultiValue`, and `ParameterInput` then draws the value as one badge per entry - each carrying an ✗ that
  takes that value out of the string - with a box at the end of the row to type another one into. The kind
  stays `Text`, there is no new `ParameterKind`, and the wire shape stays a string.
- A source that cannot answer says so by throwing: `GetInventoryAsync` / `CheckAsync` failures travel to the
  scan service, which logs them and skips that watch. Returning an empty list instead means "this cluster
  runs nothing", which for an inventory watch asking for release watches removes the linked watch - and the
  recorded versions - of every image it failed to see. Read every namespace, or the whole cluster, before
  building any version, so one unreadable namespace cannot half-answer a scan.
- A registry token is nobody's to configure: the `oci` source reads the `WWW-Authenticate` challenge a registry
  answers a tag list with instead of hard-coding one registry's token endpoint, so ghcr.io, Docker Hub and a
  registry that answers the request outright all go through one path, and that exchange asks twice at most - the
  tag list, and the tag list again carrying the token; the manifests read after them travel with that same token
  rather than starting the exchange again (see `OciReleaseSource`). A challenge that source cannot answer - `Basic`,
  or a `401` still unanswered once it has the token - stays a throw for the same reason a source that failed to
  reach a cluster does: an empty tag list would read as "this image publishes nothing", and for a watch an inventory
  scan created that removes it and the versions recorded for it. The manifest of a version the range kept, and
  everything the search follows it into - a platform's manifest, a config blob - are the requests of a scan
  allowed to fail without saying so, since there the version is already known and only a published date is at
  stake: a registry that refuses a read, or writes no date anywhere down that tree, leaves the version with
  no date - the version itself was already reported and stored by the tag list, which is the request a scan of a
  dated watch makes and the only one that is never allowed to fail quietly, and no version is lost over it.
- A date read off a registry is a fact about content, not about a name, and `OciReleaseSource` keeps it against
  the repository and the `Docker-Content-Digest` the answer came with for as long as the process lives, keyed
  on a digest because a digest cannot change underneath it. Remembering is what leaves the reads below a
  version's manifest free on every ask after the first, and it is not an optimisation that buys nothing: dating
  is asked for out of a queue now, so the same version can be asked about more than once - one a refused read
  requeued, or one of a watch's backlog a pass did not reach - and each ask would otherwise pay the whole tree
  again. The version's own manifest is still asked for every time, since a tag is a mutable name and the digest
  the registry answered with is what a remembered date is true of. A version the registry gives no date for is
  remembered the same way, as a `null`, which is what stops a watch over a hundred versions whose builders wrote
  no annotation from re-paying the tree every pass; a refusal is not remembered, as it says nothing about the
  content, and `OciCreated` answers nothing for a value that is not an instant or is the epoch a build pinned
  for reproducibility writes instead of its clock (`0001-01-01T00:00:00Z`). A version whose stored row already
  carries a date a dating pass reads is not rewritten, and one a pass gives up on after `MaxAttempts` keeps
  whatever it had, which for a dated watch is no date at all.
- Dating a version is opt-in per watch (`dateVersions`) and bounded per ask (`BatchSize` versions of the queue
  per ask, with one pass free to take as many asks as it needs, `Capacity` in the queue), because the requests a
  date costs are the requests a registry's rate limit is answered to: a watch over 100 versions pays one manifest
  per version - three for a multi-platform image that annotates nothing - instead of the one request a scan would
  otherwise pay whatever that says, and that backlog is spent in the background rather than holding a scan, and a
  "scan now" request, open for a hundred versions. A queue that never drains is bounded by `MaxAttempts`; one that
  outgrows `Capacity` loses its oldest entries, which are the versions nobody complained about longest, and they
  are not put back by a later scan, which already knows those versions exist.
- A registry's own account of its budget is read rather than guessed at: `OciRetryAfter` answers a `Retry-After`
  written as seconds or as an instant - a past instant read as no wait at all - and `OciRateLimit` reads
  `X-RateLimit-Limit`, `X-RateLimit-Remaining` and `X-RateLimit-Reset` to say whether a window is spent and when
  it opens. Quota state belongs to the source and not to a watch, since a registry rate-limits the process:
  `NoteQuota` records it on the one `OciReleaseSource` `SourceRegistration` registered, and `QuotaOpenAsync` ends
  an ask while it is open. A wait no longer than `OciRetryAfter.Patient` is sat out inside a pass; anything
  longer is spent by the queue, which holds the versions where they came from and asks nothing further until a
  later pass - a dating pass never sleeps for a registry's hour, and never answers a version with the instant it
  happened to give up. A `429` on a tag list still throws, as every unreadable source does: an empty
  tag list would read as "this image publishes nothing" and, for a watch an inventory scan made, remove it and
  the versions recorded for it.
- `SourceParameterSchema.ForType` answers nothing for a type it cannot find a declaration for, and
  `MissingRequired` leaves unknown keys alone: a source is free to read a parameter the web app knows
  nothing about, so a watch of a `fake` or `test` type still saves.
- "Signed in" means one thing: a valid `ReleaseRadar.Session` cookie. Both sign-in modes mint it through
  the session scheme with the same two claims (`radar.sign-in`, `radar.display-name`), so nothing downstream
  asks how the browser got in.
- Reads stay open; only creating, replacing, deleting a watch and the scan routes check the session.
- Local passwords are hashed at startup and a configured value the hasher can read is treated as a stored
  hash, which is why a typed password holding a `$` is still hashed. Never log a password, and answer a
  wrong account and a wrong password identically.
- `Auth.CookieSecure` follows the browser: `true` needs https to reach the app, which is why
  `appsettings.Development.json` turns it off.
- Keep `app.UseAuthentication()` before the `SignInGuard.RequireSignIn` middleware: the guard reads the
  session the cookie scheme produces. The sign-in endpoints are mapped after `app.UseAntiforgery()`.
- `/signin/password` is the one endpoint with `.DisableAntiforgery()`: its body is a form, and a browser
  cannot post a form with the JSON content type the watch endpoints take, so those keep their validation.
- The `401`s live in the handlers, so `/openapi/v1.json` does not show them; adding
  `.Produces<ProblemHttpResult>(401)` to those routes has no effect on the document.

## Tests

`src/ReleaseRadar.Core.Tests` covers the source implementations, the version model and what the parameter
classes declare and read back - the `oci` token exchange and the reads that follow it over a
`RegistryHttpClientFactory` that answers the way a registry needing one does, which is where challenging a tag
list, fetching the token the challenge names, retrying with it, and never asking about a tag the version range
threw away are pinned down; where the dates are settled is the same fake asked of `ScanThenDate`, which scans a
watch and then answers the dates its scan owed - a manifest's created annotation, going down from an index that
annotates nothing to one platform's manifest and that manifest's config blob, keeping the date against the digest
rather than paying that tree again the next time the same content is asked about, and a refusal or a tree with no
readable date in it answering a version with nothing rather than with the moment this process looked. The two halves
are pinned apart: a scan of a dated watch reports its versions carrying no date and asks nothing but the tag list,
while a watch whose box is off answers its versions with the scan's own instant and still asks only the tag list,
and a queue the size of a wide watch is worked through by `DateVersionsAsync` without a second tag list or token
exchange, a `429` naming an hour leaves its versions undated and asks one manifest, a `Retry-After` of a second is
sat out and the versions after it are asked about, and a window the `X-RateLimit-*` headers say is spent asks no
manifest at all; `VersionDatingQueueTests` and `OciQuotaTests` are where the queue's own bounds - one batch per
ask, a drain that keeps taking batches until a batch answers nothing, no version queued twice, a give-up that leaves
a later pass free to try again - and every spelling of `Retry-After` and `X-RateLimit-*` are settled;
`src/ReleaseRadar.Shared.Tests` covers deduplication, the release feed's published-then-detection ordering
(including where an undated version lands, and that a tie in the published date is broken by detection so paging
stays stable), `SourceId` attribution, paging, feed shaping, `FeedFilter` - both query spellings and the blank
type that asks for the versions no watch answers a type for - source registration, `SourceParameterSchema`
and `OciReleaseWatches` - the latter is where creating a watch for an observed image, linking it, and removing
the linked watch of an image that stops being observed are pinned down - including that every registered
source has a non-empty schema, which is what keeps a source and its form from drifting apart. Paging is
pinned down in `PageTests` (the wire shape, and which numbers a page keeps to itself) and in the feed tests
that walk a feed page after page, which is where "no row repeated, none left out", a `skip` past the end
of a feed that has shrunk, and the total of a grouped feed being its rows rather than the versions behind
them are settled - a filtered feed's `Total` settled alongside them, since that total is the filtered store's
count, not the whole feed's;
`src/ReleaseRadar.Web.Tests` covers the sign-in layer - `AuthSettings` and `LocalAccounts`
on their own, and everything else over an in-process host that mounts the same `SignInPipeline` calls
`Program.cs` makes, the real API route groups and the real sign-in endpoints, with a loopback identity
provider for the external flow - and, over those route groups, what `?type=` and `?source=` answer with and
the filter the `Link` headers of a filtered page carry. Nothing in the tests reaches the internet.
Run them with `dotnet test ReleaseRadar.slnx`.
