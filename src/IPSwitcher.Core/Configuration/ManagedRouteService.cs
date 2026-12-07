using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.Core.Configuration;

/// <summary>
/// Remembers which routes IPSwitcher created. Only those are removed when a profile is replaced; routes from users,
/// other programs or Windows stay.
/// </summary>
public sealed class ManagedRouteService(IDocumentStore<List<ManagedRoute>> store) : CachedCollection<ManagedRoute>(store)
{
    public IReadOnlyList<ManagedRoute> Routes => Items;

    /// <summary>Adds the removal of own routes that the new state does not contain.</summary>
    public InterfaceTarget Complete(NetworkAdapterInfo adapter, ChangeRequest change)
    {
        // When editing an interface directly, the user decides about every route.
        var target = change.Target;
        if (adapter.Configuration is not { } current || !target.AffectsRouting || change.Reason == ChangeReason.ManualChange)
        {
            return target;
        }

        var owned = Items.Where(m => m.InterfaceGuid == adapter.Id).Select(m => m.Route).ToList();
        var obsolete = current.StaticRoutes.Concat(current.TemporaryRoutes)
            .Where(r => owned.Contains(r) && !target.Routes.Contains(r) && !target.StaticRoutes.Contains(r));
        return target with { RemovedRoutes = [.. target.RemovedRoutes.Union(obsolete)] };
    }

    /// <summary>
    /// Called before the change, so that after a crash the routes are still recognized as our own.
    /// </summary>
    public Task ClaimAsync(InterfaceSnapshot before, InterfaceTarget target)
    {
        var created = target.GetCreatedRoutes(before).Select(r => new ManagedRoute(before.Interface.InterfaceGuid, r)).Except(Items).ToList();
        return created.Count == 0 ? Task.CompletedTask : UpdateAsync(routes => routes.AddRange(created));
    }

    /// <summary>Drops the claim on routes that were removed or, after a failure, do not exist.</summary>
    public Task ReleaseAsync(InterfaceSnapshot before, InterfaceTarget target, OperationStatus status)
    {
        if (status is OperationStatus.Unknown or OperationStatus.FailedRollbackIncomplete)
        {
            return Task.CompletedTask;
        }

        var gone = status == OperationStatus.Succeeded ? target.RemovedRoutes.Except(target.Routes) : target.GetCreatedRoutes(before);
        var released = gone.Select(r => new ManagedRoute(before.Interface.InterfaceGuid, r)).Intersect(Items).ToList();
        return released.Count == 0 ? Task.CompletedTask : UpdateAsync(routes => routes.RemoveAll(released.Contains));
    }
}
