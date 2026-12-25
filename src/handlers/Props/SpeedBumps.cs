using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

public static class SpeedBumps
{
    private static readonly PrefabSpawner _spawner = new(
        "assetbundles/speedbump",
        "assets/toaster's rink/speedbump.prefab",
        RinkProps.SpeedBumps);

    public static IReadOnlyList<GameObject> SpawnedObjects => _spawner.SpawnedObjects;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>("speedbumps",
            (_, p) => _spawner.SetEnabled(p.enabled));
    }
}
