# ReleaseRadar Agents

ReleaseRadar is a system for monitoring and tracking software releases from various sources. It consists of several key components that work together to watch for new releases and notify users.

## Core Components

### 1. Web Application (`ReleaseRadar.Web`)
- **Purpose**: The user interface for managing watch configurations and viewing release events
- **Technology**: ASP.NET Core Blazor Server
- **Functionality**: 
  - Provides a web-based UI for managing watches
  - Displays release events
  - Allows users to configure watch settings

### 2. Worker Service (`ReleaseRadar.Worker`)
- **Purpose**: The background service that performs release monitoring
- **Technology**: .NET Generic Host Worker
- **Functionality**:
  - Periodically checks configured sources for new releases
  - Uses dependency injection to load available watch sources
  - Maintains state of previously detected releases
  - Runs every 5 minutes by default

### 3. Data Layer (`ReleaseRadar.Data.EntityFramework`)
- **Purpose**: Data persistence layer for watch configurations and release events
- **Technology**: Entity Framework Core with PostgreSQL
- **Functionality**:
  - Stores watch configurations
  - Tracks release events and prevents duplicate notifications
  - Provides repository patterns for data access

## Watch Sources

### GitHub Watch Source (`GitHubWatchSource`)
- **Type**: `github`
- **Purpose**: Monitors GitHub repositories for new releases
- **Parameters**:
  - `owner`: GitHub username or organization
  - `repo`: Repository name
  - `version`: Version range to filter (e.g., "9.*.*")
  - `includePrerelease`: "true" or "false" to include pre-releases

### OCI Watch Source (`OciWatchSource`)
- **Type**: `oci`
- **Purpose**: Monitors OCI/Docker registries for new image tags
- **Parameters**:
  - `registry`: Registry URL (e.g., "registry-1.docker.io")
  - `image`: Image name (e.g., "library/nginx")
  - `version`: Version range to filter (e.g., "*.*")
  - `includePrerelease`: "true" or "false" to include pre-releases

## Core Interfaces and Classes

### `IWatchSource`
- **Purpose**: Interface for all release monitoring sources
- **Methods**:
  - `string Type`: Unique identifier for the source type
  - `Task<IReadOnlyList<ReleaseEvent>> CheckAsync(WatchConfiguration config, CancellationToken token)`: Check for new releases

### `WatchConfiguration`
- **Purpose**: Configuration for a specific watch
- **Properties**:
  - `Name`: Friendly name for the watch
  - `Type`: Source type (e.g., "github", "oci")
  - `Parameters`: Key-value pairs for source-specific configuration

### `ReleaseEvent`
- **Purpose**: Represents a detected release
- **Properties**:
  - `Version`: Version string
  - `PublishedAt`: Date/time the release was published
  - `Url`: URL to the release details
  - `SourceId`: ID of the source that detected this release

### `IWatchRepository`
- **Purpose**: Interface for managing watch configurations and release events
- **Methods**:
  - `Task<List<WatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)`: Get all watch configurations
  - `Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)`: Check if a version is new
  - `Task SaveEventAsync(Guid id, ReleaseEvent ev, CancellationToken stoppingToken)`: Save a detected release event

## Architecture

The system follows a plugin-based architecture where:
1. The Worker service discovers available `IWatchSource` implementations at startup
2. Each watch configuration specifies a source type
3. When the worker runs, it checks each configured watch using the appropriate source
4. New releases are stored in the repository to avoid duplicate notifications
5. The Web application provides a UI to manage configurations and view results

The system is designed to be extensible - new source types can be added by implementing the `IWatchSource` interface and registering them with the dependency injection container.