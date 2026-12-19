# ReleaseRadar

ReleaseRadar is a system for monitoring and tracking software releases from various sources. It consists of several key components that work together to watch for new releases and notify users.

## Key Features

- Monitor GitHub repositories for new releases
- Monitor OCI/Docker registries for new image tags
- Monitor plain HTTP endpoints for releases
- **New**: Monitor Kubernetes clusters for running images (inventory source)
- **New**: API and UI that show newly detected versions, for both kinds of watch
- **New**: Sign in for the watch forms, with a local account or an authorization-code provider
- **New**: Ask an inventory watch to turn every image it observes into an `oci` release watch
- **New**: Ask an `oci` watch to date its versions from the registry, with that dating queued in the background

## Core Components

### 1. Web Application (`ReleaseRadar.Web`)
- **Purpose**: The user interface for managing watch configurations and viewing new versions
- **Technology**: ASP.NET Core Blazor Server
- **Functionality**:
  - Provides a web-based UI for managing watches
  - Serves the version APIs under `/api` (see [Version API](#version-api))
  - Displays newly detected releases and inventory versions
  - Allows users to configure watch settings
  - Signs browsers in, with a local account or an external provider (see [Sign-in](#sign-in))
  - Hosts the background scan loop, so scans also happen while the web app runs

Pages:

| Page | Shows |
| --- | --- |
| `/configurations` | All release and inventory watches, with edit/delete actions |
| `/releases` | New release versions, newest published first, and a filter by source or source type |
| `/inventory/versions` | Observed inventory versions plus what each image runs right now |
| `/signin` | The sign-in page: the provider link and the password form |
| `/openapi/v1.json` | The generated OpenAPI document for all of the routes below |

### 2. Worker Services (`ReleaseRadar.ReleaseSources.Worker`, `ReleaseRadar.InventorySources.Worker`)
- **Purpose**: The background services that perform release and inventory monitoring
- **Technology**: .NET Generic Host Worker
- **Functionality**:
  - Periodically check configured watches for new versions (every 5 minutes by default, configurable through `ReleaseRadar:ScanIntervalMinutes`)
  - Use dependency injection to load available sources
  - Maintain state of previously detected versions so nothing is reported twice
  - Share the scan logic (`ReleaseScanService` / `InventoryScanService`) with the web app's "scan now" endpoints

### 3. Data Layer (`ReleaseRadar.Data.EntityFramework`)
- **Purpose**: Data persistence layer for watch configurations and detected versions
- **Technology**: Entity Framework Core with PostgreSQL
- **Functionality**:
  - Stores watch configurations
  - Tracks detected versions and prevents duplicate notifications
  - Provides repository patterns for data access

Duplicate protection lives in the database as well as in the scan loop: unique indexes on
`Releases (SourceId, Version)` and `InventoryVersions (SourceId, Name, Version)` make a
second insert of the same version fail, which the repositories treat as "already known".

### 4. Shared Layer (`ReleaseRadar.Shared`)
- **Purpose**: Types and services used by both the web app and the workers
- **Functionality**:
  - View models for the wire (`ReleaseEventView`, `InventoryVersionView`) that join in the watch name
  - Feed services (`ReleaseFeedService`, `InventoryVersionFeedService`) that page and order the stored versions
  - `ScanSummary`, the outcome of one scan, including the release watches an inventory scan created and removed
  - `OciReleaseWatches`, which turns the images an inventory watch observes into `oci` release watches linked
    back to the watch that made them, and answers the linked watches whose images it no longer observes
  - `SourceRegistration`, which registers every source implementation found in the loaded assemblies
  - `SourceParameterSchema`, which reads what a source type asks of the person configuring a watch

## Version model

`ReleaseEvent` was renamed to `Release`, and a version detected by a watch now carries:

- `PublishedAt`: what the source says, and nullable - a source that asks a registry for published dates reports
  its versions carrying no date and fills it in afterwards (see `dateVersions`), and a registry that writes no
  date anywhere readable leaves it empty rather than dressed up as a build date. Where a date is supplied it can
  be much older than the detection, since a source may backfill releases published years ago
- `DetectedAt`: when this ReleaseRadar watch first saw the version, and the only thing that is always known

"New" therefore means **published first**: the release feed and the `/releases` screen sort by `PublishedAt`,
newest first, with `DetectedAt` breaking a tie - and since `PublishedAt` can be missing, a version nothing has
dated is placed at the moment the watch saw it, the earliest it can have been published, which is a key rather
than a stored date. Inventory screens still sort by `DetectedAt`: an observed image has no published date at all.
Neither ever sorts by the version string (string sorting puts `v10` before `v2`).

Inventory entries are `InventoryVersion` rows: an image `Name`, the `Version` in use, `DetectedAt`
and the `SourceId` of the watch that observed them.

A watch's `version` range is asked of the tag a source found, not parsed out of it: a registry answers an
image with names like `latest` and `1-alpine`, and a repository tags a release `latest` as well, so such a
name is out of the range rather than a fault in the watch. `TagRange` is the one question both sources ask.

## Release Sources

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
  - `dateVersions`: "true" or "false" to ask the registry when each version was published (see below)

#### Asking a registry for a token (`ghcr.io`, Docker Hub)

A registry that will not hand an image's tags to a request it has not authenticated says so rather than
failing quietly: a `401` whose `WWW-Authenticate` header describes the exchange to make. For ghcr.io that
header is `Bearer realm="https://ghcr.io/token",service="ghcr.io",scope="repository:org/image:pull"` -
Docker Hub answers with the same shape. Nobody configures a registry token, so the source makes that
exchange itself: it asks for the tags, and when the answer is a Bearer challenge it fetches a token at the
`realm` with the challenge's own `service` and `scope` as the query, then asks for the tags again carrying
that token as `Authorization: Bearer`.

The challenge is read rather than one registry's token endpoint hard-coded, which is what lets one source
watch ghcr.io, Docker Hub and anything else following the scheme. The `scope` a tag list challenges with
already names the image the request was about, so it is asked for as the registry spelled it, escaped
(`repository%3Aorg%2Fimage%3Apull`), and the token is read from either spelling a registry uses - `token`
or `access_token` - which `OciRegistryChallenge` and `OciTokenResponse` are the two types carrying that.

A registry that answers the request outright is still asked exactly once, so nothing here costs a watch
that needs no token. A challenge that is not a Bearer one, or a `401` still unanswered after the token was
fetched, is a registry asking for credentials somebody would have to configure: the source says it could not
answer, which is what lets the scan log that watch and go on with the others rather than reporting an
image that runs nothing. What a repository's token turns out to be - including that it needs none - is
remembered for the life of the process rather than rediscovered per request, which is what lets the queue of
dates (see below) travel with the token a tag list was answered with instead of starting the exchange again for
a pass that reads manifests and blobs and never reads a tag list at all.

#### Dating the tags a watch keeps (`dateVersions`)

A tag list answers with names and nothing else, and never with when the image behind a name was built. Reading
that back is what `dateVersions` asks a watch to want, and it is not free: every version the watch's range keeps
costs one request for the manifest of that tag, and a multi-platform image - the majority for any popular image -
is answered as an index of platforms that says nothing about when its platforms were built, so the read continues
into one of the platforms that index names, by digest, and from there into the config blob almost every build
writes its `created` into. That is up to three requests per version per image, on every interval, which is how a
registry's rate limit starts answering a watch that asks too much.

So a watch created through the form or the API starts with the box unticked, and its versions are reported at
the moment the scan saw them - one request, the tag list, whatever the range keeps. Ticked, a scan asks the
registry for nothing else at all: it reports and saves every version the range kept, with **no published date**,
and puts all of them in the scan service's queue of undated versions. The queue drains beside the scans rather
than inside them, `25` versions at a time (`VersionDatingQueue.BatchSize`) and as many batches in a row as it
needs, until it is empty or a registry says it is full, so `POST /api/releases/scan` answers as soon as the
versions are known and the dates arrive afterwards, written onto the rows the scan saved. Until one arrives the
published column of `/releases` shows an em-dash, which is a fact rather than a placeholder: nothing is invented
for a version a date has not been read for, and `DetectedAt` never moves, so a backfilled date cannot make a
version new - it moves where the version sits in a feed sorted by published date, and never whether it is reported
again. Only versions a scan reported are ever queued, so a version already recorded when a watch was ticked keeps
the date its own scan gave it.

| Who gets a dated watch | Why |
| --- | --- |
| A watch made in the form or by `POST` | The box starts unticked: dating costs requests, and a reader may only care that a version appeared |
| A watch an inventory scan created | That watch exists to say when a version of the image it observes was published |
| A watch with no `dateVersions` key at all | Written before the key existed: an upgrade does not silently switch dates a reader is looking at off |

```
POST /api/sources/releases
{ "name": "nginx", "type": "oci",
  "parameters": { "registry": "registry-1.docker.io", "image": "library/nginx", "version": "*",
                  "includePrerelease": "false", "dateVersions": "true" } }
```

A registry that says it has had enough is believed, and the queue is what spends the wait it names:

- a `429` naming a wait of five seconds or less (`Retry-After` as a count of seconds or as an instant) is sat
  out, and the versions after it are dated;
- a longer one ends that dating pass and leaves every version where it came from, in the queue with one attempt
  spent, asking nothing further until the next scan: the wait is honoured without a thread holding onto it and
  without a half-dated version being saved at the wrong instant;
- `X-RateLimit-Remaining: 0` - with `X-RateLimit-Limit` above it - and an `X-RateLimit-Reset` still in the future
  are read the same way, and end a pass before a refusal ever says so, so a watch asks no manifest at all while
  the window a registry publishes about its own budget is open;
- asked repeatedly to wait without being told how long, the source doubles its own gap between passes up to
  fifteen minutes rather than asking on every interval at the rate it is being told to stop asking at.

A date once read is kept for as long as the process lives, against that image's repository and the
`Docker-Content-Digest` the answer came with, because a digest names content that cannot change underneath it.
That matters more now a version can be asked about more than once: a queued version whose read was refused goes
back for another attempt, and a watch's backlog is worked through over several passes. The version's own manifest
is still asked for every time - a tag is a mutable name, and the digest the registry answered with is what a
remembered date is true of - while everything below it is read once, and a version this registry gives no date
for is remembered that way too, which is what stops a watch over a hundred versions whose builders wrote no
annotation from re-paying the deep tree every pass forever.

### HTTP Release Source (`HttpReleaseSource`)
- **Type**: `http` (implemented by subclasses)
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
  - `namespace`: Comma-separated Kubernetes namespaces to check (default: "default"); left empty it checks every namespace
  - `includePrerelease`: "true" or "false" to include pre-releases
  - `createReleaseWatches`: "true" or "false" (see below)
  - `keepReleaseWatches`: "true" or "false" (see below)

#### Watching the images an inventory watch finds (`createReleaseWatches`, `keepReleaseWatches`)

An inventory watch normally only says what version of an image is running. With
`createReleaseWatches` set to `true`, every image it observes also becomes an ordinary `oci`
release watch, so the new-versions feed starts reporting when a new version of that image is
published anywhere in its registry:

| Observed image | Created watch |
| --- | --- |
| `nginx` | `registry: registry-1.docker.io`, `image: library/nginx` |
| `registry.example.com/radar/agent` | `registry: registry.example.com`, `image: radar/agent` |
| `registry:5000/redis` | `registry: registry:5000`, `image: redis` |

The created watch inherits `includePrerelease` from the inventory watch, gets `dateVersions` written down
explicitly either way - it is a watch made to answer when a version was published, and an absent key would be a
question about it rather than an answer - and gets no `version` range: nobody
writing an inventory watch knows which versions of that image they care about, so the watch reports what the
registry answers with and can be narrowed from the UI afterwards. A range someone types in later reads the
versions among those tags, and a name like `latest` is out of it rather than an error.

The watches are normal watches: they show up in `/configurations` and under
`GET /api/sources/releases`, and renaming or deleting one is done through the same endpoints. They
are only created, never updated, and an image another watch already tracks - a hand-written one, or
one an earlier scan made - is skipped, so repeated scans do not pile up copies. The count lands in
`ScanSummary.createdWatches`.

A watch a scan made also remembers which inventory watch made it, in a `CreatedByInventoryWatchId`
column that has no place in a create or update body. That link is what lets the next scan tidy up: when
the cluster stops running an image, the watch that scan made for it is removed - and the versions
recorded for it go with it, the same way deleting a watch from the UI or the API does. That counts in
`ScanSummary.removedWatches`. A watch someone made by hand carries no link, so no scan removes it however
much its image disappears; neither does the watch of another inventory watch, and one that a person has
since changed to another source type belongs to them by now. Set `keepReleaseWatches` to `true` to switch
that cleanup off for the watch: the release watches it made then stay as ordinary watches. A watch that
stopped asking for `createReleaseWatches` stops cleaning up too - it is done managing watches it made.

Deleting the inventory watch itself leaves the watches it created alone: with nothing linked to them any
more they are ordinary watches, and the configurations page says so in its "Created by" column.

This needs somewhere to store the watch. The web app has the Entity Framework repository, so scans
there create and remove them; the standalone inventory worker keeps only inventory watches in memory, so
there the option does nothing beyond a line in the log.

## Watch parameters

A watch carries its parameters as a dictionary of strings, and that stays the wire shape. What a source
type asks for, and what each value deserves in a form, is declared once per type by a parameter class:

| Type | Parameters class |
| --- | --- |
| `github` | `GitHubReleaseParameters` |
| `oci` | `OciReleaseParameters` |
| `kubernetes` | `KubernetesInventoryParameters` |

Every property of such a class is marked `SourceParameter` with the key it is stored under, the label to
show above it, the kind of control its value asks for (`Text`, `Url` or `Boolean`), whether a watch may
leave it out, what the field starts with, an example to offer in the box, a line of help under it, and the
order a form should offer it in. Everything but the kind can be left out: an unset key becomes the camel-cased
property name, an unset label that name read as words (`repo` is offered as "Repository"), and a parameter
is required unless it says otherwise. The class itself is marked `SourceParameters("<type>")`, naming the
type the way a watch does. A flag is a `bool` in that class and the text `"true"` in a watch, which is how
the sources read it (`ParameterText`). A flag can also say what a watch that leaves the key out means, which
is not always what the form starts it off with: `dateVersions` on an `oci` watch is offered unticked, and a
watch carrying no such key is dated anyway. A parameter that names several values stays one string for the same
reason: the `namespace` of a `kubernetes` watch carries its namespaces separated by commas and reads back as
a list, and an empty value is an answer rather than a missing one - it means every namespace in the cluster.
Declaring that property as a list of strings is what the schema answers as `IsMultiValue`, and the form then
shows the value as one badge per name, each carrying an ✗ to take that name back out, with a box at the end
of the row to type another one into. `ParameterValues` is the split and join both the form and the source read
by, so the badges and the stored string cannot disagree.

The source reads the same class - `GitHubReleaseParameters.ReadFrom(config.Parameters)` - so a scan and a
form cannot disagree about a key's spelling. `SourceParameterSchema` is how the rest of the application
finds the declaration: it looks for the class marked with a type name across the loaded assemblies, the way
`SourceRegistration` finds the sources themselves, so a new source type brings its own fields and nothing
has to be registered.

The create and edit forms offer one field per declared parameter - a text box, a URL box or a tick box -
starting each one off with its default, and a field that is not required says so in its label. The `POST`
and `PUT` watch endpoints check the required parameters too and answer `400` naming the keys that are
missing; a key the type says nothing about is left alone, since a source is free to read a parameter this
application has never heard of.

## Version API

All routes live under `/api`. `PUT` and `DELETE` take `watchId`, and both release and inventory
watches have the same shape. Deleting a watch also deletes the versions recorded for it.

Reading is open to everyone. The routes that change something - create, replace, delete a watch, and
both scan routes - need a signed-in session; see [Sign-in](#sign-in).

| Method | Route | Notes |
| --- | --- | --- |
| `GET` | `/api/sources/releases/types` | Registered release source types |
| `POST` | `/api/sources/releases` | Create a release watch, returns `Location` |
| `PUT` | `/api/sources/releases/{watchId}` | Replace a release watch |
| `DELETE` | `/api/sources/releases/{watchId}` | Delete a release watch and its versions |
| `GET` | `/api/sources/releases` | Every release watch |
| `GET` | `/api/sources/releases/{watchId}` | One release watch |
| `POST` | `/api/releases/scan` | Scan every release watch now, returns a `ScanSummary` |
| `POST` | `/api/releases/scan/{watchId}` | Scan one release watch |
| `GET` | `/api/releases[?take=&skip=&type=&source=]` | New releases, newest published first; `type` is a source type, `source` a watch id |
| `GET` | `/api/releases/latest` | One row per watch: the newest version that watch has seen |
| `GET` | `/api/releases/{watchId}[/latest]` | New releases for one watch |

`take` and `skip` cut a page out of one feed, and the answer says which page it is - `{items,take,skip,total,hasMore}`
- rather than leaving a caller to remember a page size. The two filters belong to the same question: `total` is the
size of the filtered feed, and `Link` headers name the pages around it with the filter spelled into their query, so
a filtered page, a filtered bookmark and a filtered `curl` call are one page. A `take` left out or beyond the feed's
cap answers with that feed's own page size rather than a `400`, and a `skip` past the end of a feed that has shrunk
lands on the last row still there.

A recorded version carries no source type of its own, so `type=oci` answers which watches are `oci` and keeps the
versions recorded for those; the rows of `/api/releases` therefore carry a `sourceType` of the watch that recorded
them. `type=` - a type that is there and empty - is the other question: the versions no watch is left to answer a
type for, which is what the "No source type" option of the `/releases` dropdown asks for.
| `GET` | `/api/sources/inventory/types` | Registered inventory source types |
| `POST` \| `PUT` \| `DELETE` | `/api/sources/inventory[/{watchId}]` | Create / replace / delete an inventory watch |
| `GET` | `/api/sources/inventory[/{watchId}]` | Every inventory watch, or one |
| `POST` | `/api/inventory/versions/scan[/{watchId}]` | Scan inventory watches now |
| `GET` | `/api/inventory/versions[?take=&skip=]` | Observed versions, newest detection first |
| `GET` | `/api/inventory/versions/current` | One row per watched image: the version in use |

## Sign-in

The watch forms are for signed-in browsers. Everything that only reads - `/releases`,
`/inventory/versions`, and every `GET` under `/api` - stays open to whoever asks.

Two ways to sign in. They are configured separately, and both end in the same session cookie
(`ReleaseRadar.Session`), so the rest of the application only has to know about that cookie.

- **Local accounts** - `Auth.Accounts[]` with `SignIn`, `DisplayName` and `Password`. The configured
  password is hashed when the application starts and only the hash is kept; if the configured value is
  not already a hash, the startup log prints the hashed form to put in the configuration instead. An
  empty `Password` leaves that account out, which is how local sign-in is switched off.
- **External provider** - `Auth.External` with a client id and secret and the three authorization-code
  endpoints, plus scopes, PKCE and the two claim paths. Any authorization-code provider fits, since all
  three endpoints come from the configuration. An empty `ClientId` switches external sign-in off.

```json
"Auth": {
  "SessionMinutes": 480,
  "CookieSecure": true,
  "Accounts": [
    {
      "SignIn": "ops",
      "DisplayName": "Ops",
      "Password": "AQAAAAIAAYagAAAAE...the hash the startup log suggests..."
    }
  ],
  "External": {
    "DisplayName": "corp SSO",
    "ClientId": "release-radar",
    "ClientSecret": "...",
    "AuthorizationEndpoint": "https://idp.example/authorize",
    "TokenEndpoint": "https://idp.example/token",
    "UserInformationEndpoint": "https://idp.example/userinfo",
    "UsePkce": true,
    "Scopes": [ "openid" ],
    "IdClaimPath": "sub",
    "DisplayNameClaimPath": "name"
  }
}
```

| Route | Notes |
| --- | --- |
| `GET /configurations` | An unsigned browser is sent to `/signin?return=/configurations` |
| `GET /signin` | The sign-in page: the provider link and the password form |
| `POST /signin/password` | The form target; on a match mints the session cookie and redirects to `return` |
| `GET /signin/external` | Starts the provider flow, with PKCE when `UsePkce` |
| `GET /signin/external/callback` | Where the provider sends the browser back; this is the callback URL to register with it |
| `GET /signin/signout` | Drops the session cookie |

An API client that is not signed in gets `401` with a `problem+json` body from the routes above, never
a redirect into the sign-in page. The generated OpenAPI document does not list those `401`s: the check
lives in the handlers, not in the route metadata.

`CookieSecure` controls the `Secure` attribute of the session cookie: `true` needs the browser to reach
the application over https, which is why the development configuration turns it off. The provider's
`redirect_uri` is built from the incoming request for the same reason: behind a proxy that terminates
https, the forwarded headers have to reach the application or the callback URL it registers comes out
as `http://`. Signing out clears the cookie in the browser; a cookie value that was already handed over
stays usable until it expires.

## Architecture

The system follows a plugin-based architecture where:
1. `SourceRegistration` discovers every `IReleaseSource` and `IInventorySource` implementation in the loaded assemblies at startup (the implementations live in `ReleaseRadar.Core`, not in the entry assembly)
2. Each watch configuration specifies a source type
3. When a scan runs, each configured watch is checked using the appropriate source
4. New versions are stored in the repository to avoid duplicate notifications
5. The Web application provides a UI to manage configurations and view results

The system is designed to be extensible - new source types can be added by implementing the
`IReleaseSource` or `IInventorySource` interface; both the web app and the workers pick them up.

## Getting Started

1. Point `ReleaseRadar.Web` at a PostgreSQL instance (see `src/ReleaseRadar.Web/appsettings.json`)
2. Apply the migrations: `dotnet ef database update -p src/ReleaseRadar.Data.EntityFramework -s src/ReleaseRadar.Web`
3. Run the web app: `dotnet run --project src/ReleaseRadar.Web`. It serves the UI, the API and the
   periodic scan loop.
4. Sign in. The development configuration has an account `demo` with password `demo-password`
   (`appsettings.Development.json`); anywhere else, put accounts under `Auth.Accounts` or a provider
   under `Auth.External`.
5. Add watches in the UI (`/configurations`) or with `POST /api/sources/releases` /
   `POST /api/sources/inventory`
5. Trigger a scan right away with `POST /api/releases/scan` or `POST /api/inventory/versions/scan`,
   otherwise the loop runs on its interval

The standalone workers can be run separately. They keep their watch list in memory and seed it
from the web app's API.

## Tests

`dotnet test ReleaseRadar.slnx` runs `ReleaseRadar.Core.Tests` (the source implementations, the version
model, what a source type declares about its parameters, the queue that dates versions in the background and
the waits a registry publishes about its own budget), `ReleaseRadar.Shared.Tests` (deduplication, `DetectedAt`
ordering, paging, feed shaping, source registration and the parameter schema) and `ReleaseRadar.Web.Tests`
(the sign-in layer).

## Kubernetes Integration

The Kubernetes inventory source allows you to:
- Check which container images are currently running in your Kubernetes cluster
- View the exact versions of images currently deployed
- Compare these with external release sources to identify outdated components

To use the Kubernetes inventory source, specify configuration parameters like:
```json
{
  "type": "kubernetes",
  "name": "cluster-images",
  "parameters": {
    "namespace": "production",
    "includePrerelease": "false"
  }
}
```

The `namespace` parameter takes as many namespaces as you separate with commas - `"production, staging"`
is watched as two namespaces, asked for one after the other - and left empty it watches the whole cluster
in a single request, which is what a watch that says nothing about namespaces means:

```json
{
  "type": "kubernetes",
  "name": "everything-the-cluster-runs",
  "parameters": {
    "namespace": "",
    "createReleaseWatches": "true"
  }
}
```

Namespaces are asked for, never guessed at: a watch that names none asks for all of them, and one that
names several asks for each. One entry is recorded per image however many namespaces run it, since what the
watch observes is the image and the version it is on. A namespace this watch cannot read stops the whole
read rather than leaving it half answered, because a partial inventory would look like the images of the
namespaces it missed had stopped running - and a watch with `createReleaseWatches` removes the release watch
of an image it no longer observes.

Note: The Kubernetes integration needs permission to read pods where the watch looks: in the namespaces it
names, or across the cluster when it names none.
