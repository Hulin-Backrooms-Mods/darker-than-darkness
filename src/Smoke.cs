using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

internal static class Smoke
{
    static string root, mod;
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static Type GameType(string name)
    {
        return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Backrooms." + name)).First(t => t != null);
    }
    static object New(string name) { return Activator.CreateInstance(GameType(name)); }
    static void Set(object o, string field, object value) { o.GetType().GetField(field, F).SetValue(o, value); }
    static object Get(object o, string field) { return o.GetType().GetField(field, F).GetValue(o); }
    static int Main(string[] args)
    {
        root = args[0]; mod = args[1];
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { mod, Path.Combine(root, "BackroomsRPG_Data", "Managed"), Path.Combine(root, "BepInEx", "core") })
                if (File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
            return null;
        };
        try
        {
            var game = Assembly.LoadFrom(Path.Combine(root, "BackroomsRPG_Data", "Managed", "Assembly-CSharp.dll"));
            Assembly.LoadFrom(Path.Combine(root, "BackroomsRPG_Data", "Managed", "Backrooms.Data.dll"));
            var plugin = Assembly.LoadFrom(Path.Combine(mod, "DarkerThanDarkness.dll")).GetType("DarkerThanDarkness.Plugin", true);
            Assert(plugin.Assembly.GetManifestResourceNames().Contains("DarkerThanDarkness.CrimsonClouds.png"), "Embedded cloud texture");
            foreach (string visual in new[] { "VisualCards", "VisualFire", "VisualTick", "ShowVisualRitual", "CaptureHitFlash" })
                Assert(plugin.GetMethod(visual, F) != null, "Missing visual method " + visual);
            plugin.GetField("validateOnly", F).SetValue(null, true);
            object instance = FormatterServices.GetUninitializedObject(plugin);
            plugin.GetMethod("Awake", F).Invoke(instance, null);
            var server = game.GetType("Backrooms.GameServer", true);
            var player = server.GetNestedType("Player", F);
            var enemy = server.GetNestedType("Enemy", F);
            Assert(player != null && enemy != null, "Nested game types");
            foreach (string name in new[] { "StartEvent", "Meets", "ApplyOutcome", "EnterLevel", "StartCombat", "CombatMusic", "EnemyAct", "DamageEnemy", "AttackRoll", "DoCombatActionCore", "DoCombatAction", "AdvanceTurn", "ResolvePlayerGroup", "PartyKnowsTactic", "IsValidCombatAction", "UseTactic", "EndEnemyAction", "Check", "Change", "AddTrait", "RemoveTrait", "EndGame", "TargetOrFirst" })
                Assert(server.GetMethods(F).Any(m => m.Name == name), "Missing server method " + name);
            foreach (string name in new[] { "Trait", "Ending", "Enemy" })
                Assert(game.GetType("Backrooms.GameContent", true).GetMethods(F).Any(m => m.Name == name), "Missing content method " + name);
            var step = plugin.GetMethod("SkillStep", F);
            int[] expected = { 0, 1, 2, 3, 4, 1, 2, 3, 4, 1 };
            for (int i = 0; i < expected.Length; i++)
                Assert((int)step.Invoke(null, new object[] { i + 1 }) == expected[i], "Skill sequence at round " + (i + 1));
            object p = FormatterServices.GetUninitializedObject(player);
            player.GetField("character", F).SetValue(p, "tianxuan");
            Assert((bool)plugin.GetMethod("Tianxuan", F).Invoke(null, new[] { p }), "Tianxuan recognition");
            player.GetField("character", F).SetValue(p, "other");
            Assert(!(bool)plugin.GetMethod("Tianxuan", F).Invoke(null, new[] { p }), "Other character recognition");
            object outcome = New("Outcome");
            Set(outcome, "learn", "l6666_a_rice");
            plugin.GetMethod("OutcomePrefix", F).Invoke(null, new[] { outcome, p });
            object req = New("Requirement");
            Set(req, "known", "dtd_eaten");
            object[] knows = { "dtd_eaten", false };
            Assert(!(bool)plugin.GetMethod("GlobalKnowledgePrefix", F).Invoke(null, knows) && (bool)knows[1], "Global event filter passes custom marker");
            knows = new object[] { "dtd_not_eaten", false };
            Assert(!(bool)plugin.GetMethod("GlobalKnowledgePrefix", F).Invoke(null, knows) && (bool)knows[1], "Global event filter passes leave marker");
            knows = new object[] { "native_knowledge", false };
            Assert((bool)plugin.GetMethod("GlobalKnowledgePrefix", F).Invoke(null, knows), "Native knowledge remains unchanged");
            object[] meet = { p, req, false };
            Assert(!(bool)plugin.GetMethod("MeetsPrefix", F).Invoke(null, meet) && (bool)meet[2], "Eater can face boss");
            Set(req, "known", "dtd_not_eaten");
            meet = new object[] { p, req, true };
            Assert(!(bool)plugin.GetMethod("MeetsPrefix", F).Invoke(null, meet) && !(bool)meet[2], "Eater cannot leave");
            object ev = New("EventDef"), opt = New("EventOption");
            Set(opt, "text", "轉身離開");
            Array options = Array.CreateInstance(GameType("EventOption"), 1);
            options.SetValue(opt, 0); Set(ev, "options", options);
            object clone = plugin.GetMethod("MakeTorii", F).Invoke(null, new[] { ev });
            var changed = (Array)Get(clone, "options");
            Assert(changed.Length == 2 && options.Length == 1 && Get(opt, "requirement") == null, "Torii clone is independent");
            object def = New("EnemyDef");
            Set(def, "id", "dtd_scarlet_girl");
            object foe = FormatterServices.GetUninitializedObject(enemy);
            enemy.GetField("def", F).SetValue(foe, def);
            enemy.GetField("maxHp", F).SetValue(foe, 1000000);
            object[] hp = { foe, 0 };
            plugin.GetMethod("HpPrefix", F).Invoke(null, hp);
            Assert((int)hp[1] == 1000000, "Lethal damage is blocked");
            hp = new object[] { foe, 999996 };
            plugin.GetMethod("HpPrefix", F).Invoke(null, hp);
            Assert((int)hp[1] == 1000000, "Nonlethal damage is also blocked");
            var mods = new ArrayList { "test" };
            plugin.GetMethod("NoBossModsPostfix", F).Invoke(null, new object[] { def, mods });
            Assert(mods.Count == 0, "Boss modifiers are cleared");
            object[] keeper = { "dtd_doorkeeper", null };
            plugin.GetMethod("AddKeeperLookup", F).Invoke(null, keeper);
            Assert(keeper[1] != null, "Doorkeeper has a custom character definition");
            object[] originalCharacter = { "native-test", keeper[1] };
            plugin.GetMethod("AddKeeperLookup", F).Invoke(null, originalCharacter);
            Assert(ReferenceEquals(originalCharacter[1], keeper[1]), "Original character lookups preserve their result");
            Assert(((string[])Get(keeper[1], "startItems")).Contains("dtd_ink_blade"), "Doorkeeper starts with the repairable blade");
            object[] ritual = { "dtd_keeper_ritual", null };
            Assert(!(bool)plugin.GetMethod("KeeperSkillLookup", F).Invoke(null, ritual) &&
                (bool)Get(ritual[1], "oncePerLevel"), "Ritual uses the per-floor skill limit");
            object guest = FormatterServices.GetUninitializedObject(GameType("Profile"));
            plugin.GetMethod("EnsureCharacterUnlockList", F).Invoke(null, new[] { guest });
            var unlocks = (System.Collections.Generic.List<string>)Get(guest, "unlockedCharacters");
            unlocks.Add("existing");
            plugin.GetMethod("EnsureCharacterUnlockList", F).Invoke(null, new[] { guest });
            Assert(ReferenceEquals(unlocks, Get(guest, "unlockedCharacters")) && unlocks.Count == 1, "Guest picker has a list without replacing existing unlocks");
            object blade = plugin.GetField("InkBlade", F).GetValue(null);
            Assert((int)Get(blade, "durability") == 50 && (int)Get(blade, "damage") == 5 && (bool)Get(blade, "noAttack"), "Ink blade base stats and sealed normal attack");
            foreach (string skill in (string[])Get(blade, "skills"))
            {
                object[] lookup = { skill, null };
                Assert(!(bool)plugin.GetMethod("KeeperSkillLookup", F).Invoke(null, lookup), "Ink blade skill " + skill);
            }
            var runType = plugin.GetNestedType("KeeperRun", F);
            var ritualRun = Activator.CreateInstance(runType, true);
            runType.GetField("RitualRound", F).SetValue(ritualRun, 7);
            runType.GetField("AttacksLeft", F).SetValue(ritualRun, 5);
            var beginRound = plugin.GetMethod("BeginRitualRound", F);
            Assert(!(bool)beginRound.Invoke(null, new object[] { ritualRun, 7 }), "No attack in activation round");
            for (int round = 8; round <= 12; round++)
            {
                Assert((bool)beginRound.Invoke(null, new object[] { ritualRun, round }), "Ritual round " + round);
                Assert(!(bool)beginRound.Invoke(null, new object[] { ritualRun, round }), "No duplicate attack in round " + round);
                runType.GetField("AttacksLeft", F).SetValue(ritualRun, 12 - round);
            }
            Assert(!(bool)beginRound.Invoke(null, new object[] { ritualRun, 13 }), "Ritual ends after five attacks");
            Console.WriteLine("PASS: hook signatures, 9 rounds, character, offering gates, event clone, HP guard, no boss modifiers, visual methods and cloud resource");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
