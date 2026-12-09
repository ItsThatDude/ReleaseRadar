# ReleaseRadar

ReleaseRadar is a system for monitoring and tracking software releases from various sources. It consists of several key components that work together to watch for new releases and notify users.

## Key Features

- Monitor GitHub repositories for new releases
- Monitor OCI/Docker registries for new image tags
- **New**: Monitor Kubernetes clusters for running images (inventory source)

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
  - Uses dependency injection to load available release sources
  - Maintains state of previously detected releases
  - Runs every 5 minutes by default

### 3. Data Layer (`ReleaseRadar.Data.EntityFramework`)
- **Purpose**: Data persistence layer for watch configurations and release events
- **Technology**: Entity Framework Core with PostgreSQL
- **Functionality**:
  - Stores watch configurations
  - Tracks release events and prevents duplicate notifications
  - Provides repository patterns for data access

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

### Kubernetes Inventory Source (`KubernetesInventorySource`)
- **Type**: `kubernetes`
- **Purpose**: Monitors Kubernetes cluster for currently running images (inventory)
- **Parameters**:
  - `kubeconfig`: Path to kubeconfig file (optional, uses in-cluster config if not specified)
  - `context`: Kubernetes context to use (optional)
  - `namespace`: Kubernetes namespace to check (default: "default")
  - `includePrerelease`: "true" or "false" to include pre-releases

## Architecture

The system follows a plugin-based architecture where:
1. The Worker service discovers available `IReleaseSource` and `IInventorySource` implementations at startup
2. Each watch configuration specifies a source type
3. When the worker runs, it checks each configured watch using the appropriate source
4. New releases are stored in the repository to avoid duplicate notifications
5. The Web application provides a UI to manage configurations and view results

The system is designed to be extensible - new source types can be added by implementing the `IReleaseSource` or `IInventorySource` interface and registering them with the dependency injection container.

## Getting Started

1. Configure your release sources in `src/ReleaseRadar.Worker/Program.cs`
2. Run the worker service to start monitoring
3. Access the web UI to view release events and manage watches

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

Note: The Kubernetes integration requires appropriate RBAC permissions to read pods in the specified namespace.