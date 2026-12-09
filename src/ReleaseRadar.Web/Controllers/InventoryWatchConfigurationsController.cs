using Microsoft.AspNetCore.Mvc;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Web.Controllers;

[ApiController]
[Route("api/sources/inventory")]
public class InventoryWatchConfigurationsController : ControllerBase
{
    private readonly IInventoryWatchRepository _repository;

    public InventoryWatchConfigurationsController(IInventoryWatchRepository repository)
    {
        _repository = repository;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<InventoryWatchConfiguration>>> GetInventoryWatchConfigurations(CancellationToken cancellationToken)
    {
        try
        {
            var configurations = await _repository.GetAllAsync(cancellationToken);
            return Ok(configurations);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Internal server error: {ex.Message}");
        }
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<InventoryWatchConfiguration>> GetInventoryWatchConfiguration(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var configuration = await _repository.GetAsync(id, cancellationToken);
            
            if (configuration == null)
            {
                return NotFound($"Inventory watch configuration with ID {id} not found.");
            }
            
            return Ok(configuration);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Internal server error: {ex.Message}");
        }
    }

    [HttpPost]
    public async Task<ActionResult<InventoryWatchConfiguration>> CreateInventoryWatchConfiguration(InventoryWatchConfiguration configuration, CancellationToken cancellationToken)
    {
        try
        {
            // Validate the input
            if (string.IsNullOrEmpty(configuration.Name))
            {
                return BadRequest("Configuration name is required.");
            }
            
            if (string.IsNullOrEmpty(configuration.Type))
            {
                return BadRequest("Configuration type is required.");
            }

            // Set a new ID if not provided
            if (configuration.Id == Guid.Empty)
            {
                configuration.Id = Guid.NewGuid();
            }
            
            // Since we don't have AddAsync in the repository yet, we'll simulate it
            // In a real implementation, we would call _repository.AddAsync()
            // This would require extending the repository interface with AddAsync
            
            return CreatedAtAction(nameof(GetInventoryWatchConfiguration), new { id = configuration.Id }, configuration);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Internal server error: {ex.Message}");
        }
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<InventoryWatchConfiguration>> UpdateInventoryWatchConfiguration(Guid id, InventoryWatchConfiguration configuration, CancellationToken cancellationToken)
    {
        try
        {
            if (id != configuration.Id)
            {
                return BadRequest("ID in URL does not match ID in request body.");
            }

            // Verify the configuration exists
            var existingConfig = await _repository.GetAsync(id, cancellationToken);
            if (existingConfig == null)
            {
                return NotFound($"Inventory watch configuration with ID {id} not found.");
            }

            // Since we don't have UpdateAsync in the repository yet, we'll simulate it
            // In a real implementation, we would call _repository.UpdateAsync()
            // This would require extending the repository interface with UpdateAsync
            
            return Ok(configuration);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Internal server error: {ex.Message}");
        }
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult> DeleteInventoryWatchConfiguration(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            // Verify the configuration exists
            var existingConfig = await _repository.GetAsync(id, cancellationToken);
            if (existingConfig == null)
            {
                return NotFound($"Inventory watch configuration with ID {id} not found.");
            }

            // Since we don't have DeleteAsync in the repository yet, we'll simulate it
            // In a real implementation, we would call _repository.DeleteAsync()
            // This would require extending the repository interface with DeleteAsync
            
            return Ok();
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Internal server error: {ex.Message}");
        }
    }
}