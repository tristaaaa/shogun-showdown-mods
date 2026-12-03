using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TileEnums;

namespace WeaponCooldowns
{
    [BepInPlugin("com.flargington.shogunshowdown.weaponcooldowns", "Weapon Cooldowns", "1.2")]
    public class Plugin : BaseUnityPlugin
    {
        // Only weapons whose setting differs from the game default; the config is read once at startup
        internal static readonly Dictionary<Type, int> Overrides = new Dictionary<Type, int>();

        private void Awake()
        {
            // ConfigWriter.Save writes the file instead, in a shorter layout
            Config.SaveOnConfigSet = false;
            ConfigWriter.Config = Config;
            ConfigWriter.Metadata = Info.Metadata;

            int gameMaxCooldown = Attack.maxCooldown;
            ConfigWriter.RangeMax = gameMaxCooldown;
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
            ConfigWriter.Save();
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

        private static readonly Dictionary<string, ConfigEntry<int>> Entries = new Dictionary<string, ConfigEntry<int>>();

        internal static void Apply(string enchantment, ref int cooldownDelta)
        {
            if (!Entries.TryGetValue(enchantment, out ConfigEntry<int> entry))
            {
                int gameDefault = cooldownDelta;
                entry = Config.Bind("Enchantments", enchantment, gameDefault,
                    new ConfigDescription($"Cooldown this enchantment adds to a tile. Game default: {gameDefault}",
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
    // BepInEx writes a full comment block above every setting. The weapon and enchantment lists instead get
    // one block per section, with only the default above each setting. Other sections keep BepInEx's layout.
    internal static class ConfigWriter
    {
        internal static ConfigFile Config;
        internal static BepInPlugin Metadata;
        internal static int RangeMax;

        private static readonly Dictionary<string, string> ListSections = new Dictionary<string, string>
        {
            ["Cooldowns"] = "Starting cooldown in turns for each weapon.",
            ["Enchantments"] = "Cooldown each enchantment adds to a tile. Each one is added the first time it is offered in a run, with the game's value as its default.",
        };

        // Settings in the file that have not been loaded yet, such as enchantments not offered so far this session
        private static readonly PropertyInfo OrphanedEntries = AccessTools.Property(typeof(ConfigFile), "OrphanedEntries");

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
            string sharedRange = new AcceptableValueRange<int>(0, RangeMax).ToDescriptionString();
            Dictionary<string, string> knownDefaults = ReadWrittenDefaults();

            using (StreamWriter writer = new StreamWriter(Config.ConfigFilePath, false, new UTF8Encoding(false)))
            {
                writer.WriteLine($"## Settings file was created by plugin {Metadata.Name} v{Metadata.Version}");
                writer.WriteLine($"## Plugin GUID: {Metadata.GUID}");
                writer.WriteLine();
                foreach (var section in rows.GroupBy(r => r.definition.Section).OrderBy(g => g.Key))
                {
                    writer.WriteLine($"[{section.Key}]");
                    bool list = ListSections.TryGetValue(section.Key, out string description);
                    if (list)
                    {
                        writer.WriteLine();
                        writer.WriteLine($"## {description}");
                        writer.WriteLine("# Setting type: Int32");
                        writer.WriteLine(sharedRange);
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
                            if (range != null && range != sharedRange)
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

        // "Section.Key" -> default, from the "# Default value" line this writer put above each setting last time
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
