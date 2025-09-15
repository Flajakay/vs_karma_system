using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace KarmaSystemServerSide
{
    [HarmonyPatch]
    public class KarmaTemporalStabilityPatch : ModSystem
    {
        private static ICoreServerAPI sapi;
        private static KarmaSystemModSystem karmaSystem;
        private Harmony harmony;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            karmaSystem = api.ModLoader.GetModSystem<KarmaSystemModSystem>();
            
            if (karmaSystem == null)
            {
                api.World.Logger.Error("[KarmaTemporalStabilityPatch] KarmaSystemModSystem not found!");
                return;
            }

            if (!Harmony.HasAnyPatches("karmasystem.temporalstability"))
            {
                harmony = new Harmony("karmasystem.temporalstability");
                harmony.PatchAll();
                api.World.Logger.Notification("[KarmaTemporalStabilityPatch] Harmony patches applied successfully");
            }
        }

        // Patch the EntityBehaviorTemporalStabilityAffected.OnGameTick method to modify stability decay based on karma
        [HarmonyPrefix]
        [HarmonyPatch("Vintagestory.GameContent.EntityBehaviorTemporalStabilityAffected", "OnGameTick")]
        public static void OnGameTick_Prefix(EntityBehaviorTemporalStabilityAffected __instance, float deltaTime)
        {
            try
            {
                if (karmaSystem == null || sapi == null) return;

                // Only process for player entities
                if (!(__instance.entity is EntityPlayer playerEntity)) return;
                if (!(playerEntity.Player is IServerPlayer serverPlayer)) return;

                // Get player's karma and apply decay multiplier to TempStabChangeVelocity
                EnumKarmaLevel playerKarma = karmaSystem.GetPlayerKarma(serverPlayer.PlayerUID);
                float karmaDecayMultiplier = GetKarmaStabilityDecayMultiplier(playerKarma);

                // Modify the stability change velocity based on karma
                // Only apply decay multiplier when losing stability (negative change)
                if (__instance.TempStabChangeVelocity < 0.0)
                {
                    __instance.TempStabChangeVelocity *= karmaDecayMultiplier;
                }

               // sapi.World.Logger.VerboseDebug($"[KarmaTemporalStabilityPatch] Applied karma decay multiplier {karmaDecayMultiplier:F2} to player {serverPlayer.PlayerName} ({playerKarma})");
            }
            catch (Exception ex)
            {
                sapi?.World?.Logger?.Error($"[KarmaTemporalStabilityPatch] Error in OnGameTick_Prefix: {ex}");
            }
        }

        // Patch the SystemTemporalStability.Event_OnEntityDeath method to modify stability recovery based on karma
        [HarmonyPostfix]
        [HarmonyPatch("Vintagestory.GameContent.SystemTemporalStability", "Event_OnEntityDeath")]
        public static void Event_OnEntityDeath_Postfix(Entity entity, DamageSource damageSource)
        {
            try
            {
                if (karmaSystem == null || sapi == null) return;

                Entity killerEntity = damageSource?.GetCauseEntity();
                if (killerEntity?.WatchedAttributes == null || !killerEntity.WatchedAttributes.HasAttribute("temporalStability")) 
                    return;

                if (entity.Properties?.Attributes == null) return;

                float stabrecovery = entity.Properties.Attributes["onDeathStabilityRecovery"].AsFloat();
                if (stabrecovery <= 0f) return;

                // Find the player who killed this entity
                IServerPlayer killerPlayer = null;
                if (killerEntity is EntityPlayer playerEntity && playerEntity.Player is IServerPlayer serverPlayer)
                {
                    killerPlayer = serverPlayer;
                }

                if (killerPlayer == null) return;

                // Get player's karma and apply recovery multiplier
                EnumKarmaLevel playerKarma = karmaSystem.GetPlayerKarma(killerPlayer.PlayerUID);
                float karmaRecoveryMultiplier = GetKarmaStabilityRecoveryMultiplier(playerKarma);

                // Calculate modified recovery amount
                float modifiedRecovery = stabrecovery * karmaRecoveryMultiplier;

                // Apply the modified recovery (subtract original, add modified)
                double currentStab = killerEntity.WatchedAttributes.GetDouble("temporalStability", 1.0);
                double newStab = Math.Min(1.0, currentStab - stabrecovery + modifiedRecovery);
                
                killerEntity.WatchedAttributes.SetDouble("temporalStability", newStab);

                //sapi.World.Logger.Debug($"[KarmaTemporalStabilityPatch] Applied karma recovery multiplier {karmaRecoveryMultiplier:F2} to player {killerPlayer.PlayerName} ({playerKarma})");
            }
            catch (Exception ex)
            {
                sapi?.World?.Logger?.Error($"[KarmaTemporalStabilityPatch] Error in Event_OnEntityDeath_Postfix: {ex}");
            }
        }

        private static float GetKarmaStabilityDecayMultiplier(EnumKarmaLevel karma)
        {
            return karma switch
            {
                EnumKarmaLevel.Divine => 0.1f,
                EnumKarmaLevel.White => 0.6f,
                EnumKarmaLevel.Blue => 0.8f,
                EnumKarmaLevel.Green => 1f,
                EnumKarmaLevel.Yellow => 1.2f,
                EnumKarmaLevel.Red => 1.4f,
                EnumKarmaLevel.Black => 6f,
                _ => 1f
            };
        }

        private static float GetKarmaStabilityRecoveryMultiplier(EnumKarmaLevel karma)
        {
            return karma switch
            {
                EnumKarmaLevel.Divine => 1.6f,
                EnumKarmaLevel.White => 1.4f,
                EnumKarmaLevel.Blue => 1.2f,
                EnumKarmaLevel.Green => 1f,
                EnumKarmaLevel.Yellow => 0.8f,
                EnumKarmaLevel.Red => 0.6f,
                EnumKarmaLevel.Black => 0.4f,
                _ => 1f
            };
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll("karmasystem.temporalstability");
        }
    }
}