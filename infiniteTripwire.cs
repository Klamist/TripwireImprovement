using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace infiniteTripwire;

[BepInPlugin("ciallo.inftripwire", "Tripwire Grenade Improvement", "1.3.0")]
[BepInDependency("com.sptushonka.core")]
public sealed class NoTripwirePlugin : BasePlugin
{
    internal static ConfigEntry<bool> NoConsumption = null!;
    internal static ConfigEntry<float> BoomDelayReduce = null!;
    internal static ConfigEntry<int> EffectiveSeconds = null!;
    internal static ConfigEntry<float> MaxHeightDifference = null!;
    internal static ConfigEntry<float> MaxTripwireLength = null!;

    public override void Load()
    {
        NoConsumption = Config.Bind("General", "Infinite Tripwire", true);
        BoomDelayReduce = Config.Bind("General", "Reduce Explosion Delay (?)", 0f,
            new ConfigDescription(
                "Decrease time (in second) before boom. Higher than grenade's fuse value will make instant explosion." +
                "\nWarning: Partisan's F-1 trap is also changed (=3.5s - this)",
                new AcceptableValueRange<float>(0f, 5f)));
        EffectiveSeconds = Config.Bind("General", "Effective Seconds", 3600);
        MaxHeightDifference = Config.Bind("General", "Max Height Diff", 1.5f,
            new ConfigDescription("", new AcceptableValueRange<float>(0.2f, 3f)));
        MaxTripwireLength = Config.Bind("General", "Max Length", 5f,
            new ConfigDescription("", new AcceptableValueRange<float>(3f, 10f)));

        new SimulatePlantTripwirePatch().Enable();
        new SetupTripwireStakesPatch().Enable();
        new ValidateTripwirePositionAIPatch().Enable();
        new InitializeTripwireVisualPlacerPatch().Enable();
        new ActivatePlantedGrenadePatch().Enable();
    }
}

internal sealed class SimulatePlantTripwirePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(
        typeof(ItemManipulator),
        nameof(ItemManipulator.SimulatePlantTripwire),
        new[] { typeof(InventoryController), typeof(ThrowWeap), typeof(PlantingKit) });

    [PatchPrefix]
    private static bool Prefix(
        InventoryController controller,
        ThrowWeap tripwire,
        PlantingKit plantingKit,
        ref OperationResult<PlantTripwireResult> __result)
    {
        if (!NoTripwirePlugin.NoConsumption.Value)
            return true;

        var discardResult = ItemManipulator.Discard(tripwire, controller, true);
        if (discardResult.Failed)
        {
            __result = discardResult.Error;
            return false;
        }

        var combinedResult = new CombinedOperationResult(
            new ISyncOperationResult[] { discardResult.Value });
        __result = new PlantTripwireResult(tripwire, plantingKit, combinedResult);
        return false;
    }
}

internal sealed class SetupTripwireStakesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(
        typeof(TripwireSynchronizableObject), nameof(TripwireSynchronizableObject.SetupStakes));

    [PatchPrefix]
    private static void Prefix(TripwireSynchronizableObject __instance)
    {
        TripwireSynchronizableObject.MAX_HEIGHT_DIFFERENCE = NoTripwirePlugin.MaxHeightDifference.Value;

        var instanceSettings = __instance.TripwiresSettings;
        instanceSettings.InertSeconds = NoTripwirePlugin.EffectiveSeconds.Value;
        instanceSettings.MaxLength = NoTripwirePlugin.MaxTripwireLength.Value;
        instanceSettings.MinLength = 0.1f;
        instanceSettings.MaxHeightDifference = NoTripwirePlugin.MaxHeightDifference.Value;

        var globalSettings = Singleton<GlobalConfiguration>.Instance.TripwiresSettings;
        globalSettings.MaxLength = NoTripwirePlugin.MaxTripwireLength.Value;
        globalSettings.MinLength = 0.1f;
        globalSettings.MaxHeightDifference = NoTripwirePlugin.MaxHeightDifference.Value;
    }
}

internal sealed class ValidateTripwirePositionAIPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(
        typeof(TripwireSynchronizableObject),
        nameof(TripwireSynchronizableObject.ValidateTripwirePositionAI),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(bool) });

    [PatchPrefix]
    private static void Prefix()
    {
        var maximumHeightDifference = NoTripwirePlugin.MaxHeightDifference.Value;
        TripwireSynchronizableObject.MAX_HEIGHT_DIFFERENCE = maximumHeightDifference;
        Singleton<GlobalConfiguration>.Instance.TripwiresSettings.MaxHeightDifference = maximumHeightDifference;
    }

    [PatchPostfix]
    private static void Postfix(
        Vector3 playerPosition,
        Vector3 firstPosition,
        Vector3 secondPosition,
        ref bool __result)
    {
        var heightDifference = Mathf.Abs(secondPosition.y - firstPosition.y);
        var maximumHeightDifference = NoTripwirePlugin.MaxHeightDifference.Value;
        if (__result || heightDifference <= 0.2f || heightDifference > maximumHeightDifference)
            return;

        __result = TripwireSynchronizableObject.ValidateTripwirePositionPlayer(
            playerPosition, firstPosition, secondPosition);
    }
}

internal sealed class InitializeTripwireVisualPlacerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(
        typeof(TripwireVisualPlacer), nameof(TripwireVisualPlacer.Init), new[] { typeof(ThrowWeap) });

    [PatchPrefix]
    private static void Prefix()
    {
        TripwireSynchronizableObject.MAX_HEIGHT_DIFFERENCE = NoTripwirePlugin.MaxHeightDifference.Value;

        var settings = Singleton<GlobalConfiguration>.Instance.TripwiresSettings;
        settings.MaxPreviewLength = NoTripwirePlugin.MaxTripwireLength.Value;
        settings.MaxLength = NoTripwirePlugin.MaxTripwireLength.Value;
        settings.MinLength = 0.1f;
        settings.MaxHeightDifference = NoTripwirePlugin.MaxHeightDifference.Value;
        settings.GroundDotProductTolerance = 0.1f;
    }
}

internal sealed class ActivatePlantedGrenadePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(
        typeof(GrenadeFactory),
        nameof(GrenadeFactory.Create),
        new[]
        {
            typeof(GrenadeSettings), typeof(Vector3), typeof(Quaternion), typeof(Vector3),
            typeof(ThrowWeap), typeof(int), typeof(float), typeof(bool), typeof(bool)
        });

    [PatchPrefix]
    private static void Prefix(ref float prewarm, bool isBeingPlanted)
    {
        if (isBeingPlanted)
            prewarm = NoTripwirePlugin.BoomDelayReduce.Value;
    }
}
