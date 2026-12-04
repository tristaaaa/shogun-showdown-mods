using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Parameters;

namespace WeaponRebalances
{
    [BepInPlugin("com.flargington.shogunshowdown.weaponrebalances", "Weapon Rebalances", "1.3")]
    public class Plugin : BaseUnityPlugin
    {
        // Only weapons whose setting differs from the game default; the config is read once at startup
        internal static readonly Dictionary<Type, int> Cooldowns = new Dictionary<Type, int>();
        internal static readonly Dictionary<Type, int> Damage = new Dictionary<Type, int>();
        internal static readonly Dictionary<Type, int> UpgradeSlots = new Dictionary<Type, int>();

        private void Awake()
        {
            // ConfigWriter.Save writes the file instead, in a shorter layout
            Config.SaveOnConfigSet = false;
            ConfigWriter.Config = Config;
            ConfigWriter.Metadata = Info.Metadata;

            int gameMaxCooldown = Attack.maxCooldown;
            ConfigEntry<int> maxCooldown = Config.Bind("General", "MaxCooldown", gameMaxCooldown,
                new ConfigDescription($"Highest cooldown any weapon can have, including after upgrades. Weapons above it are lowered to it, and upgrades that would raise a weapon past it are not offered. Game default: {gameMaxCooldown}",
                    new AcceptableValueRange<int>(0, gameMaxCooldown)));
            // A plain static field that the Cooldown setter and the upgrade checks read every time
            Attack.maxCooldown = maxCooldown.Value;

            // GetTypesFromAssembly skips types that fail to load instead of throwing like Assembly.GetTypes
            List<(Type type, string name, int cooldown, int damage)> weapons = new List<(Type, string, int, int)>();
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Attack).Assembly)
                .Where(t => t.IsSubclassOf(typeof(Attack)) && !t.IsAbstract)
                .OrderBy(t => t.Name))
            {
                try
                {
                    // Both are constant getters, so an instance that skipped its constructor can still report them
                    Attack attack = (Attack)FormatterServices.GetUninitializedObject(type);
                    string name = type.Name.EndsWith("Attack") ? type.Name.Substring(0, type.Name.Length - "Attack".Length) : type.Name;
                    weapons.Add((type, name, attack.InitialCooldown, attack.InitialValue));
                }
                catch (Exception e)
                {
                    Logger.LogWarning($"Could not read the defaults of {type.Name}, skipping it: {e.Message}");
                }
            }

            // Ranges include every game default, since Bind throws on a default outside its range
            int cooldownMax = Math.Max(gameMaxCooldown, weapons.Max(w => w.cooldown));
            int damageMax = Math.Max(Attack.maxValue, weapons.Max(w => w.damage));
            int gameSlots = GameParams.numberOfUpgradeSlotsForTilesInStartingDeck;
            ConfigWriter.AddListSection("Cooldowns", "Starting cooldown in turns for each weapon.", cooldownMax);
            ConfigWriter.AddListSection("Damage", "Starting damage for each weapon. Weapons that deal no damage are not listed. Enemies using the same weapon are not affected.", damageMax);
            ConfigWriter.AddListSection("Enchantments", "Cooldown each enchantment adds to a tile. Each one is added the first time it is offered in a run, with the game's value as its default.", gameMaxCooldown);
            EnchantmentCooldowns.Config = Config;
            EnchantmentCooldowns.GameMaxCooldown = gameMaxCooldown;
            ConfigWriter.AddListSection("UpgradeSlots", $"Upgrade slots a new tile of each weapon gets. Left at {gameSlots}, the game decides as usual: {gameSlots} for the starting deck and a random 2 to 4 for new-tile rewards. Any other number is used for every new tile of that weapon.", Attack.maxMaxLevel);

            foreach ((Type type, string name, int cooldown, int damage) in weapons)
            {
                Bind("Cooldowns", name, cooldown, cooldownMax, type, Cooldowns);
                // Value -1 means the weapon deals no damage (HasValue is Value >= 0)
                if (damage >= 0)
                {
                    Bind("Damage", name, damage, damageMax, type, Damage);
                }
                Bind("UpgradeSlots", name, gameSlots, Attack.maxMaxLevel, type, UpgradeSlots);
            }
            ConfigWriter.Save();

            Harmony harmony = new Harmony("com.flargington.shogunshowdown.weaponrebalances");
            harmony.CreateClassProcessor(typeof(EnchantmentCooldownPatch)).Patch();
            // Every tile goes through Attack.Initialize, so skip the weapon patches when nothing changed
            if (Cooldowns.Count + Damage.Count + UpgradeSlots.Count > 0)
            {
                harmony.CreateClassProcessor(typeof(AttackInitializePatch)).Patch();
                harmony.CreateClassProcessor(typeof(RestoreTilePatch)).Patch();
                harmony.CreateClassProcessor(typeof(EnemyTilePatch)).Patch();
            }
            Logger.LogInfo($"Weapon Rebalances loaded ({weapons.Count} weapons, {Cooldowns.Count} cooldowns, {Damage.Count} damage values and {UpgradeSlots.Count} upgrade slot counts changed from the game default, max cooldown {Attack.maxCooldown})");
        }

        private void Bind(string section, string weapon, int gameDefault, int max, Type type, Dictionary<Type, int> overrides)
        {
            ConfigEntry<int> entry = Config.Bind(section, weapon, gameDefault,
                new ConfigDescription("", new AcceptableValueRange<int>(0, max)));
            if (entry.Value != gameDefault)
            {
                overrides[type] = entry.Value;
            }
        }
    }

    // Initialize is where every new tile gets its starting damage, cooldown and upgrade slots
    [HarmonyPatch(typeof(Attack), nameof(Attack.Initialize))]
    internal static class AttackInitializePatch
    {
        // Set while a tile is restored from a saved run, which keeps its saved stats,
        // and while an enemy creates the tile it is about to play
        internal static bool Skip;

        private static void Postfix(Attack __instance)
        {
            if (Skip)
            {
                return;
            }
            Type type = __instance.GetType();
            if (Plugin.Cooldowns.TryGetValue(type, out int cooldown))
            {
                __instance.Cooldown = cooldown;
            }
            if (Plugin.Damage.TryGetValue(type, out int damage))
            {
                __instance.Value = damage;
                __instance.BaseValue = damage;
            }
            if (Plugin.UpgradeSlots.TryGetValue(type, out int slots))
            {
                __instance.MaxLevel = slots;
            }
        }
    }

    // A saved tile's upgrade slots come only from the save, so the patch above would replace them
    [HarmonyPatch(typeof(TilesFactory), nameof(TilesFactory.Create), new[] { typeof(TileSaveData) })]
    internal static class RestoreTilePatch
    {
        private static void Prefix() => AttackInitializePatch.Skip = true;

        private static void Finalizer() => AttackInitializePatch.Skip = false;
    }

    // Enemies play tiles from the same weapon list, so a damage change would also change enemy attacks
    [HarmonyPatch(typeof(Enemy), "CreateAndAddTileToAttackQueue")]
    internal static class EnemyTilePatch
    {
        private static void Prefix() => AttackInitializePatch.Skip = true;

        private static void Finalizer() => AttackInitializePatch.Skip = false;
    }

    // The cooldown an enchantment adds is set on each reward and shop object in the game's scenes, not in code,
    // so each setting is created the first time that enchantment is seen, with the game's value as its default
    internal static class EnchantmentCooldowns
    {
        internal static ConfigFile Config;
        internal static int GameMaxCooldown;

        private static readonly Dictionary<string, ConfigEntry<int>> Entries = new Dictionary<string, ConfigEntry<int>>();

        internal static void Apply(string enchantment, ref int cooldownDelta)
        {
            if (!Entries.TryGetValue(enchantment, out ConfigEntry<int> entry))
            {
                int gameDefault = cooldownDelta;
                entry = Config.Bind("Enchantments", enchantment, gameDefault,
                    new ConfigDescription("",
                        // Widened to always include the game's value: Bind throws on a default outside the range
                        new AcceptableValueRange<int>(Math.Min(0, gameDefault), Math.Max(GameMaxCooldown, gameDefault))));
                Entries[enchantment] = entry;
                ConfigWriter.Save();
            }
            cooldownDelta = entry.Value;
        }
    }

    // Every method that reads cooldownDelta, so the offer text, the max-cooldown check and the upgrade all agree.
    // Attack effects (Ice, Poison...) and tile effects (FreePlay) are separate upgrade classes with the same shape.
    [HarmonyPatch]
    internal static class EnchantmentCooldownPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (Type type in new[] { typeof(AddAttackEffectTileUpgrade), typeof(AddTileEffectTileUpgrade) })
            {
                yield return AccessTools.PropertyGetter(type, nameof(TileUpgrade.Description));
                yield return AccessTools.Method(type, nameof(TileUpgrade.CanUpgradeTile));
                yield return AccessTools.Method(type, nameof(TileUpgrade.CannotUpgradeText));
                yield return AccessTools.Method(type, nameof(TileUpgrade.Upgrade));
            }
        }

        private static void Prefix(TileUpgrade __instance)
        {
            if (__instance is AddAttackEffectTileUpgrade attackEffect)
            {
                EnchantmentCooldowns.Apply(attackEffect.effect.ToString(), ref attackEffect.cooldownDelta);
            }
            else if (__instance is AddTileEffectTileUpgrade tileEffect)
            {
                EnchantmentCooldowns.Apply(tileEffect.effect.ToString(), ref tileEffect.cooldownDelta);
            }
        }
    }

    // BepInEx writes a full comment block above every setting. Each list section instead shares one description, type and range block,
    // with only the default above each setting
    internal static class ConfigWriter
    {
        internal static ConfigFile Config;
        internal static BepInPlugin Metadata;

        private static readonly Dictionary<string, (string description, string range)> ListSections = new Dictionary<string, (string, string)>();

        // Settings in the file that have not been loaded yet, such as enchantments not offered so far this session
        private static readonly PropertyInfo OrphanedEntries = AccessTools.Property(typeof(ConfigFile), "OrphanedEntries");

        internal static void AddListSection(string section, string description, int max)
        {
            ListSections[section] = (description, new AcceptableValueRange<int>(0, max).ToDescriptionString());
        }

        internal static void Save()
        {
            // Without the not-yet-loaded settings, writing the file would erase them, so let BepInEx save instead
            if (!(OrphanedEntries?.GetValue(Config) is Dictionary<ConfigDefinition, string> orphans))
            {
                Config.Save();
                return;
            }

            var rows = Config.Select(kv => (definition: kv.Key, entry: kv.Value, value: kv.Value.GetSerializedValue()))
                .Concat(orphans.Select(kv => (definition: kv.Key, entry: (ConfigEntryBase)null, value: kv.Value)));
            Dictionary<string, string> knownDefaults = ReadWrittenDefaults();

            using (StreamWriter writer = new StreamWriter(Config.ConfigFilePath, false, new UTF8Encoding(false)))
            {
                writer.WriteLine($"## Settings file was created by plugin {Metadata.Name} v{Metadata.Version}");
                writer.WriteLine($"## Plugin GUID: {Metadata.GUID}");
                writer.WriteLine();
                foreach (var section in rows.GroupBy(r => r.definition.Section).OrderBy(g => g.Key))
                {
                    writer.WriteLine($"[{section.Key}]");
                    bool list = ListSections.TryGetValue(section.Key, out var header);
                    if (list)
                    {
                        writer.WriteLine();
                        writer.WriteLine($"## {header.description}");
                        writer.WriteLine("# Setting type: Int32");
                        writer.WriteLine(header.range);
                    }
                    foreach (var row in list ? section.OrderBy(r => r.definition.Key) : (IEnumerable<(ConfigDefinition definition, ConfigEntryBase entry, string value)>)section)
                    {
                        writer.WriteLine();
                        if (!list)
                        {
                            row.entry?.WriteDescription(writer);
                        }
                        else if (row.entry == null)
                        {
                            // Not loaded yet this session, so keep the default written last time
                            if (knownDefaults.TryGetValue($"{section.Key}.{row.definition.Key}", out string known))
                            {
                                writer.WriteLine($"# Default value: {known}");
                            }
                        }
                        else
                        {
                            writer.WriteLine($"# Default value: {row.entry.DefaultValue}");
                            // An enchantment's range is widened when the game's value falls outside the shared one
                            string range = row.entry.Description.AcceptableValues?.ToDescriptionString();
                            if (range != null && range != header.range)
                            {
                                writer.WriteLine(range);
                            }
                        }
                        writer.WriteLine($"{row.definition.Key} = {row.value}");
                    }
                    writer.WriteLine();
                }
            }
        }

        // "Section.Key" -> default, from the "# Default value" line written above each setting last time
        private static Dictionary<string, string> ReadWrittenDefaults()
        {
            Dictionary<string, string> defaults = new Dictionary<string, string>();
            if (!File.Exists(Config.ConfigFilePath))
            {
                return defaults;
            }
            string section = null;
            string pendingDefault = null;
            foreach (string raw in File.ReadAllLines(Config.ConfigFilePath))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2);
                }
                else if (line.StartsWith("# Default value: "))
                {
                    pendingDefault = line.Substring("# Default value: ".Length);
                    continue;
                }
                else if (pendingDefault != null && section != null && line.Contains("="))
                {
                    defaults[$"{section}.{line.Substring(0, line.IndexOf('=')).Trim()}"] = pendingDefault;
                }
                if (!line.StartsWith("#"))
                {
                    pendingDefault = null;
                }
            }
            return defaults;
        }
    }
}
