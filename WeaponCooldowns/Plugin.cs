using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TileEnums;

namespace WeaponCooldowns
{
    [BepInPlugin("com.flargington.shogunshowdown.weaponcooldowns", "Weapon Cooldowns", "1.1")]
    public class Plugin : BaseUnityPlugin
    {
        // Only weapons whose setting differs from the game default; the config is read once at startup
        internal static readonly Dictionary<Type, int> Overrides = new Dictionary<Type, int>();

        private void Awake()
        {
            int gameMaxCooldown = Attack.maxCooldown;
            ConfigEntry<int> maxCooldown = Config.Bind("General", "MaxCooldown", gameMaxCooldown,
                new ConfigDescription($"Highest cooldown any weapon can have, including after upgrades. Weapons above it are lowered to it, and upgrades that would raise a weapon past it are not offered. Game default: {gameMaxCooldown}",
                    new AcceptableValueRange<int>(0, gameMaxCooldown)));
            // A plain static field that the Cooldown setter and the upgrade checks read every time
            Attack.maxCooldown = maxCooldown.Value;

            // GetTypesFromAssembly skips types that fail to load instead of throwing like Assembly.GetTypes
            IEnumerable<Type> attackTypes = AccessTools.GetTypesFromAssembly(typeof(Attack).Assembly)
                .Where(t => t.IsSubclassOf(typeof(Attack)) && !t.IsAbstract)
                .OrderBy(t => t.Name);

            int weaponCount = 0;
            foreach (Type type in attackTypes)
            {
                int gameDefault;
                try
                {
                    // InitialCooldown is a constant getter, so an instance that skipped its constructor can
                    // still report it. This reads each weapon's default from the game instead of a copied table.
                    gameDefault = ((Attack)FormatterServices.GetUninitializedObject(type)).InitialCooldown;
                }
                catch (Exception e)
                {
                    Logger.LogWarning($"Could not read the default cooldown of {type.Name}, skipping it: {e.Message}");
                    continue;
                }

                string weapon = type.Name.EndsWith("Attack") ? type.Name.Substring(0, type.Name.Length - "Attack".Length) : type.Name;
                ConfigEntry<int> cooldown = Config.Bind("Cooldowns", weapon, gameDefault,
                    new ConfigDescription($"Starting cooldown in turns. Game default: {gameDefault}",
                        new AcceptableValueRange<int>(0, gameMaxCooldown)));
                weaponCount++;
                if (cooldown.Value != gameDefault)
                {
                    Overrides[type] = cooldown.Value;
                }
            }

            EnchantmentCooldowns.Config = Config;
            EnchantmentCooldowns.GameMaxCooldown = gameMaxCooldown;
            Harmony harmony = new Harmony("com.flargington.shogunshowdown.weaponcooldowns");
            harmony.CreateClassProcessor(typeof(EnchantmentCooldownPatch)).Patch();
            // Every tile, enemy tiles included, goes through Attack.Initialize, so skip the patch when nothing changed
            if (Overrides.Count > 0)
            {
                harmony.CreateClassProcessor(typeof(AttackInitializePatch)).Patch();
            }
            Logger.LogInfo($"Weapon Cooldowns loaded ({weaponCount} weapons, {Overrides.Count} changed from the game default, max cooldown {Attack.maxCooldown})");
        }
    }

    // Initialize is where every new tile gets Cooldown = InitialCooldown. Upgrades then adjust from this
    // value, and tiles restored from a saved run keep the cooldown that was saved with them.
    [HarmonyPatch(typeof(Attack), nameof(Attack.Initialize))]
    internal static class AttackInitializePatch
    {
        private static void Postfix(Attack __instance)
        {
            if (Plugin.Overrides.TryGetValue(__instance.GetType(), out int cooldown))
            {
                __instance.Cooldown = cooldown;
            }
        }
    }

    // The cooldown an enchantment adds is set on each reward and shop object in the game's scenes, not in code,
    // so each setting is created the first time that enchantment is seen, with the game's value as its default
    internal static class EnchantmentCooldowns
    {
        internal static ConfigFile Config;
        internal static int GameMaxCooldown;

        private static readonly Dictionary<AttackEffectEnum, ConfigEntry<int>> Entries = new Dictionary<AttackEffectEnum, ConfigEntry<int>>();

        internal static void Apply(AddAttackEffectTileUpgrade upgrade)
        {
            if (!Entries.TryGetValue(upgrade.effect, out ConfigEntry<int> entry))
            {
                int gameDefault = upgrade.cooldownDelta;
                entry = Config.Bind("Enchantments", upgrade.effect.ToString(), gameDefault,
                    new ConfigDescription($"Cooldown this enchantment adds to a tile. Game default: {gameDefault}",
                        // Widened to always include the game's value: Bind throws on a default outside the range
                        new AcceptableValueRange<int>(Math.Min(0, gameDefault), Math.Max(GameMaxCooldown, gameDefault))));
                Entries[upgrade.effect] = entry;
            }
            upgrade.cooldownDelta = entry.Value;
        }
    }

    // Every method that reads cooldownDelta, so the offer text, the max-cooldown check and the upgrade all agree
    [HarmonyPatch]
    internal static class EnchantmentCooldownPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            Type type = typeof(AddAttackEffectTileUpgrade);
            yield return AccessTools.PropertyGetter(type, nameof(AddAttackEffectTileUpgrade.Description));
            yield return AccessTools.Method(type, nameof(AddAttackEffectTileUpgrade.CanUpgradeTile));
            yield return AccessTools.Method(type, nameof(AddAttackEffectTileUpgrade.CannotUpgradeText));
            yield return AccessTools.Method(type, nameof(AddAttackEffectTileUpgrade.Upgrade));
        }

        private static void Prefix(AddAttackEffectTileUpgrade __instance)
        {
            EnchantmentCooldowns.Apply(__instance);
        }
    }
}
