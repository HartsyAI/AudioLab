namespace AudioLab.Engine;

/// <summary>Grants or refuses a reservation just before the engine loads a model.</summary>
public interface IVramCoordinator
{
    /// <summary>Start the load immediately, mark it resident on success and dispose on failure or unload.</summary>
    /// <exception cref="VramRefusal">The model cannot safely be loaded now.</exception>
    public Task<VramLease> AcquireAsync(VramRequest request, CancellationToken cancellationToken);
}
