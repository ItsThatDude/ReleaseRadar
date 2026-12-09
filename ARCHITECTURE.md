# ReleaseRadar Architecture

## Overview

ReleaseRadar has been refactored to separate concerns into distinct worker projects:

1. **Release Sources Worker** - Handles monitoring for new releases from various sources
2. **Inventory Sources Worker** - Handles monitoring for current inventory from various sources
3. **Web Application** - Provides the UI and hosts background services for both workers

## Worker Projects

### ReleaseRadar.ReleaseSources.Worker
- **Purpose**: Monitors for new releases from sources like GitHub, OCI registries, etc.
- **Can run standalone** or as a background service within the Web application
- **Key interfaces**: `IReleaseSource`
- **Configuration**: Uses `ReleaseWatchConfiguration` with release-specific parameters

### ReleaseRadar.InventorySources.Worker
- **Purpose**: Monitors current inventory from sources like Kubernetes clusters, etc.
- **Can run standalone** or as a background service within the Web application
- **Key interfaces**: `IInventorySource`
- **Configuration**: Uses `ReleaseWatchConfiguration` with inventory-specific parameters

## Running Options

### Standalone Mode
Each worker project can be run independently:
```bash
dotnet run --project src/ReleaseRadar.ReleaseSources.Worker
dotnet run --project src/ReleaseRadar.InventorySources.Worker
```

### Web Application Mode
When running in the web application context, both worker services are automatically started as background services.

## Integration with Web Application

The web application (`ReleaseRadar.Web`) can host both worker services as background services, providing a unified interface for managing release and inventory monitoring.

## Project Dependencies

- **ReleaseRadar.Core**: Contains shared interfaces and models
- **ReleaseRadar.Shared**: Contains shared implementation (like InMemoryReleaseWatchConfigurationRepository)
- **ReleaseRadar.Data.EntityFramework**: Data persistence layer (not modified in this refactor)