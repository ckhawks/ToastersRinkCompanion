using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

public static class GoalRamps
{
    private static readonly PrefabSpawner _spawner = new(
        "assetbundles/goalramp",
        "assets/toaster's rink/goalramp.prefab",
        RinkProps.GoalRamps);

    public static IReadOnlyList<GameObject> SpawnedObjects => _spawner.SpawnedObjects;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>("goalramps",
            (_, p) => _spawner.SetEnabled(p.enabled));
    }
}
