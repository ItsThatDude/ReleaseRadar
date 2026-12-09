# Kubernetes Inventory Source Summary

## Updated Architecture

We have successfully restructured the Kubernetes integration to properly fit into ReleaseRadar's architecture by implementing an `IInventorySource` instead of an `IWatchSource`.

## Key Changes

1. **Architecture Refinement**: 
   - Created a new `IInventorySource` interface for sources that provide current inventory information
   - Updated `WatchWorker` to handle both `IReleaseSource` and `IInventorySource` types
   - Separated the concern between "release monitoring" and "inventory tracking"

2. **Proper Implementation**:
   - `KubernetesInventorySource.cs`: A dedicated inventory source that focuses on what's currently running in the cluster
   - Maintains the same configuration options as before but with the correct architectural role

## Design Philosophy

### Release Sources vs Inventory Sources

**Release Sources** (e.g., GitHub, OCI):
- Purpose: Monitor for new releases/updates
- Function: Check external sources for new versions
- Result: Detect when new releases are available

**Inventory Sources** (e.g., Kubernetes):
- Purpose: Report what's currently running in the system
- Function: Retrieve current state/running components
- Result: Provide inventory snapshot of deployed components

## Implementation Details

### Core Functionality
- Connects to Kubernetes clusters using kubeconfig or in-cluster configuration
- Retrieves all running pods in specified namespaces
- Extracts image names from containers and init containers
- Returns release events representing current running images

### Configuration
- `kubeconfig`: Path to kubeconfig file (optional, uses in-cluster config if not specified)
- `context`: Kubernetes context to use (optional)
- `namespace`: Kubernetes namespace to check (default: "default")
- `includePrerelease`: Whether to include prerelease versions

### Error Handling
- Graceful handling of Kubernetes connection issues
- Proper exception logging for debugging
- Returns empty collections on connection errors

## Benefits

1. **Architectural Correctness**: Properly separates concerns between release monitoring and inventory tracking
2. **Clear Purpose**: Users now understand that Kubernetes source shows current deployments, not new releases
3. **Extensibility**: Future inventory sources can be added with the same pattern
4. **Consistent Interface**: Follows existing patterns in the codebase

## Usage

The Kubernetes inventory source can now be added to the configuration in `src/ReleaseRadar.Worker/Program.cs`:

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

## Future Enhancements

1. **Integration with Release Sources**: Connect inventory with external release sources to identify outdated images
2. **Dashboard Integration**: Display inventory information in the web UI 
3. **Comparison Features**: Implement comparisons between inventory and release sources to highlight outdated components
4. **Enhanced Filtering**: Add more sophisticated filtering options for inventory items

This implementation correctly addresses the original requirement by providing a mechanism to check what image versions are currently running in Kubernetes clusters, which is the core purpose of an inventory source.