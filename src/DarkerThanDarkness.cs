using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Backrooms;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DarkerThanDarkness
{
    [BepInPlugin("local.hulin.darkerthandarkness", "Darker Than Darkness", "0.3.11")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        internal const string BossId = "dtd_scarlet_girl";
        internal const string CurseId = "dtd_darkness";
        internal const string EndingId = "dtd_found_you";
        internal const string LevelId = "level666_6";
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly HashSet<object> Eaters = new HashSet<object>();
        private static readonly Dictionary<object, int> Acted = new Dictionary<object, int>();
        private static readonly Dictionary<object, int> ActiveTurns = new Dictionary<object, int>();
        private static Type serverType, playerType, enemyType, contentType;
        private static EnemyDef boss;
        private static TraitDef curse;
        private static EndingDef ending;
        private static readonly System.Random NarrativeRandom = new System.Random();
        private static string Line(params string[] variants)
        {
            lock (NarrativeRandom) return variants[NarrativeRandom.Next(variants.Length)];
        }
        private static bool truce, leavingLevel;
        private static object pendingEndingServer;
        private static Plugin instance;
        private static float lastCueTime = -10f;
        private static string lastCue;
        private sealed class CardDecoration
        {
            public RectTransform root;
            public object bar;
            public readonly List<GameObject> edges = new List<GameObject>();
            public bool active;
        }
        private static readonly Dictionary<int, CardDecoration> DecoratedCards = new Dictionary<int, CardDecoration>();
        private static int lastHealthTick = -1;
        private static Harmony harmony;
        private static bool validateOnly = false;
        private static Sprite ringSprite, slashSprite;
        private static readonly Dictionary<string, MemberInfo> Members = new Dictionary<string, MemberInfo>();

        private static Type GameType(string name)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = a.GetType("Backrooms." + name);
                if (t != null) return t;
            }
            throw new TypeLoadException(name);
        }
        private static MemberInfo Member(Type t, string name)
        {
            string key = t.FullName + "." + name;
            MemberInfo m;
            if (!Members.TryGetValue(key, out m))
            {
                m = (MemberInfo)t.GetField(name, Flags) ?? t.GetProperty(name, Flags);
                if (m == null) throw new MissingMemberException(t.FullName, name);
                Members.Add(key, m);
            }
            return m;
        }
        private static object Read(object o, string name)
        {
            var m = Member(o as Type ?? o.GetType(), name);
            var f = m as FieldInfo;
            return f != null ? f.GetValue(o is Type ? null : o) : ((PropertyInfo)m).GetValue(o is Type ? null : o, null);
        }
        private static void Write(object o, string name, object value)
        {
            var m = Member(o as Type ?? o.GetType(), name);
            var f = m as FieldInfo;
            if (f != null) f.SetValue(o is Type ? null : o, value);
            else ((PropertyInfo)m).SetValue(o is Type ? null : o, value, null);
        }
        private static MethodInfo Method(Type t, string name, params Type[] args)
        {
            var m = t.GetMethod(name, Flags, null, args, null);
            if (m == null) throw new MissingMethodException(t.FullName, name);
            return m;
        }
        private static object Call(object o, string name, Type[] types, params object[] args)
        {
            return Method(o.GetType(), name, types).Invoke(o, args);
        }
        private static void Hook(MethodInfo target, string prefix = null, string postfix = null)
        {
            Func<string, HarmonyMethod> hook = n => {
                if (n == null) return null;
                var method = typeof(Plugin).GetMethod(n, Flags);
                if (method == null) throw new MissingMethodException(typeof(Plugin).FullName, n);
                var originalArgs = target.GetParameters();
                foreach (var parameter in method.GetParameters())
                {
                    string name = parameter.Name;
                    bool injected = name == "__instance" || name == "__result" || name == "__state"
                        || name == "__originalMethod" || name == "__args" || name == "__runOriginal"
                        || (name.StartsWith("___") && target.DeclaringType.GetField(name.Substring(3), Flags) != null);
                    int index;
                    bool indexed = name.StartsWith("__") && int.TryParse(name.Substring(2), out index)
                        && index >= 0 && index < originalArgs.Length;
                    if (!injected && !indexed && !originalArgs.Any(arg => arg.Name == name))
                        throw new ArgumentException("Invalid patch parameter " + name + " in " + n + " for " + target);
                }
                return new HarmonyMethod(method);
            };
            if (validateOnly) { hook(prefix); hook(postfix); return; }
            harmony.Patch(target, hook(prefix), hook(postfix));
        }
        private static void ServerHook(string name, Type[] args, string prefix = null, string postfix = null)
        {
            Hook(Method(serverType, name, args), prefix, postfix);
        }
        private void Awake()
        {
            try
            {
                instance = this;
                if (!validateOnly) InitVisualSettings();
                serverType = GameType("GameServer");
                playerType = serverType.GetNestedType("Player", Flags);
                enemyType = serverType.GetNestedType("Enemy", Flags);
                contentType = GameType("GameContent");
                if (playerType == null || enemyType == null) throw new TypeLoadException("GameServer nested types");
                Method(serverType, "EnemyStrike", enemyType, typeof(EnemyMove), playerType, typeof(bool), typeof(bool));
                Method(serverType, "Fx", GameType("FxType"), typeof(string), typeof(string), typeof(string),
                    typeof(int), typeof(int), typeof(int), typeof(int));
                curse = new TraitDef {
                    id = CurseId, name = "比黑暗還要再更黑",
                    description = "鳥居底下的黑暗覆住了視野。感知 -5、命中 -5，受到的理智傷害額外 +2。離開此樓層時消失。",
                    condition = true, selectable = false, attrBonus = new [] { 0, 0, 0, -5, 0, 0 }
                };
                ending = new EndingDef {
                    id = EndingId, title = "終於找到你了", tone = EndingTone.Neutral, shards = 0,
                    text = "你拿出伏魔娃娃，在她眼前輕輕晃了晃。她盯著它，終於慢慢轉過頭來。\n「原來是你。」她把頭湊過來。你摸了摸她的頭，紅色的長髮在指間安靜地垂下。\n鳥居後面沒有路。這一次，你決定留下來，陪她等到時間的盡頭。",
                    after = "你永遠留在了 Level 666.6。", backdrop = "level666_6"
                };
                if (!validateOnly) harmony = new Harmony("local.hulin.darkerthandarkness");
                Hook(Method(contentType, "Trait", typeof(string)), "TraitLookup");
                Hook(Method(contentType, "Ending", typeof(string)), "EndingLookup");
                ServerHook("StartEvent", new[] { typeof(EventDef), typeof(bool) }, "EventPrefix");
                ServerHook("Knows", new[] { typeof(string) }, "GlobalKnowledgePrefix");
                ServerHook("Meets", new[] { playerType, typeof(Requirement) }, "MeetsPrefix");
                ServerHook("ApplyOutcome", new[] { typeof(Outcome), playerType, typeof(List<>).MakeGenericType(playerType) }, "OutcomePrefix");
                ServerHook("EnterLevel", new[] { typeof(string) }, "EnterPrefix");
                ServerHook("RemoveTrait", new[] { playerType, typeof(string) }, "RemoveTraitPrefix");
                ServerHook("StartCombat", new[] { typeof(string[]), GameType("Aftermath"), typeof(string), typeof(List<>).MakeGenericType(playerType) }, null, "CombatPostfix");
                ServerHook("RollEnemyMods", new[] { typeof(int), typeof(EnemyDef) }, null, "NoBossModsPostfix");
                ServerHook("MoreMods6666", new[] { enemyType }, "AllowFloorEnemyModifier");
                ServerHook("Blacken6666", new[] { enemyType }, "AllowFloorEnemyModifier");
                ServerHook("CombatMusic", new[] { typeof(List<EnemyDef>) }, "MusicPrefix");
                ServerHook("EnemyAct", new[] { enemyType }, "ActPrefix");
                ServerHook("DamageEnemy", new[] { typeof(string), enemyType, typeof(int), typeof(string), typeof(string), typeof(bool), typeof(DamageType?), typeof(bool), GameType("ItemInstance"), typeof(bool) }, "DamagePrefix", "KeeperDeath");
                Hook(Method(enemyType, "set_hp", typeof(int)), "HpPrefix");
                ServerHook("AttackRoll", new[] { playerType }, null, "RollPostfix");
                ServerHook("Hurt", new[] { playerType, typeof(int), typeof(int), typeof(bool), typeof(bool) }, "CurseSanityDamage");
                ServerHook("DoCombatActionCore", new[] { playerType }, "ActionPrefix");
                ServerHook("DoCombatAction", new[] { playerType }, "PendingActionPrefix");
                ServerHook("AdvanceTurn", Type.EmptyTypes, "PendingTurnPrefix");
                ServerHook("ResolvePlayerGroup", Type.EmptyTypes, null, "ResolvePostfix");
                ServerHook("PartyKnowsTactic", new[] { typeof(EnemyDef) }, "KnowsPrefix");
                ServerHook("BuildSnapshotCore", new[] { typeof(bool) }, null, "ExposeBossTactic");
                Hook(Method(GameType("GameUI"), "RenderCombat", GameType("GameSnapshot"), GameType("PlayerView")), "FilterBossTactic", "RestoreBossTactic");
                ServerHook("IsValidCombatAction", new[] { playerType, GameType("CombatAction"), typeof(int), typeof(int), typeof(string) }, "ValidPrefix");
                ServerHook("UseTactic", new[] { playerType, enemyType }, "TacticPrefix");
                Hook(Method(GameType("GameUI"), "RenderEnemies", GameType("GameSnapshot")), "CardsPrefix", "CardsPostfix");
                Hook(Method(GameType("GameUI"), "Fire", GameType("FxEvent"), typeof(bool)), "FirePrefix");
                if (KeeperEnabled) KeeperHooks();
                else Hook(Method(GameType("GameUI"), "RenderParty", GameType("GameSnapshot")), null, "UpdateGrain");
                if (!validateOnly) Logger.LogInfo("Darker Than Darkness hooks ready.");
            }
            catch (Exception e)
            {
                if (validateOnly) throw;
                if (harmony != null) harmony.UnpatchSelf();
                Logger.LogError(e);
            }
        }
        private void Start()
        {
            if (harmony == null) return;
            try { RegisterBoss(); if (KeeperEnabled) InstallKeeper(); }
            catch (Exception e) { Logger.LogError(e); }
        }
        private static void RegisterBoss()
        {
            var original = Method(contentType, "Enemy", typeof(string)).Invoke(null, new object[] { "l6666_red_doll" }) as EnemyDef;
            var dict = (IDictionary)Read(contentType, "enemies");
            if (dict == null) throw new InvalidOperationException("Enemy catalog not ready");
            if (boss == null)
            {
                boss = new EnemyDef {
                    id = BossId, name = "紅衣少女", boss = true, hp = 1000000, armorClass = 12,
                    hit = 8, damage = 4, initiative = 10, terror = 0, terrorDC = 0, noEscape = false,
                    description = "她站在最大的鳥居底下，紅色的長髮垂到腳邊。吃過墓前供品的人，才會引來她的目光。她不會受傷，血量顯示也無法辨認。天玄觸發時她會暫停攻擊，直到有人動手。",
                    attackTexts = new[] { "紅衣少女抬起手，黑色的波紋從腳下散開。", "紅衣少女側身，細細的暗紋沿著石面流動。", "她的衣袖抖了一下，腳邊的碎葉應聲飛散。", "少女向前一步，黑光越過她鞋尖。", "她抬眼望過來，四周石柱微微發顫。" },
                    weak = new DamageType[0], resist = new DamageType[0],
                    music = original == null ? null : original.music,
                    sound = original == null ? null : original.sound,
                    tactic = "讓她想起你", tacticHint = Line(
                        "天玄可以拿出伏魔娃娃，試著喚起她的記憶。",
                        "把伏魔娃娃拿給她看，也許能讓她想起天玄。",
                        "趁她還願意聽，天玄可以拿出娃娃提起往事。",
                        "讓她看看娃娃，再等她試著叫出天玄的名字。",
                        "少女還在猶豫。天玄可以靠伏魔娃娃提醒她。"),
                    tacticAttr = Attr.Perception, tacticDC = 15,
                    tacticText = "你拿出伏魔娃娃，試著喚起她的記憶。",
                    moves = new[] {
                        new EnemyMove { name = "比黑暗還要再更黑", all = true, texts = new[] { "第一回合使全隊感知 -5、命中 -5，受到的理智傷害額外 +2，離開樓層後解除。" } },
                        new EnemyMove { name = "祭聲低語", all = true, sanityOnly = true, sanity = 6, save = Attr.Intelligence, texts = new[] { "第二、三回合及循環中的對應回合，全隊進行智力 DC 15 抵抗。失敗受 6 點、成功受 3 點理智傷害，另計減傷。" } },
                        new EnemyMove { name = "赤祭震波", all = true, hit = 8, damage = 4, texts = new[] { "抬起手，赤黑色波紋迎面撲向", "拂過衣袖，沉重的赤浪掃向", "按下掌心，擴散的環波壓向", "腳尖一點，沿著石板滾動的震波撞向", "垂下手腕，把鳥居下迴盪的紅光推向" } },
                        new EnemyMove { name = "十重血祭", hit = 100, damage = 2, texts = new[] { "讓十道細小的赤影同時落在", "讓一顆赤星突然加速，砸在", "扯低一縷流火，讓它轟在", "將盤旋的黑紅光點引向", "讓拖著火尾的赤影墜向" } }
                    }
                };
            }
            if (!dict.Contains(BossId)) dict.Add(BossId, boss);
        }
        private static bool IsBoss(object e)
        {
            if (e == null) return false;
            var d = Read(e, "def") as EnemyDef;
            return d != null && d.id == BossId;
        }
        private static void NoBossModsPostfix(EnemyDef __1, IList __result)
        {
            if (__1 != null && __1.id == BossId && __result != null) __result.Clear();
        }
        private static bool AllowFloorEnemyModifier(object __0) { return !IsBoss(__0); }
        private static bool Cursed(object p)
        {
            var list = Read(p, "traits") as IList;
            return list != null && list.Contains(CurseId);
        }
        private static void CurseSanityDamage(object __0, ref int __2)
        {
            if (__2 > 0 && Cursed(__0)) __2 += 2;
        }
        private static bool Tianxuan(object p) { return (string)Read(p, "character") == "tianxuan"; }
        private static void Log(object s, string text) { Call(s, "Log", new[] { typeof(string) }, text); }
        private static bool TraitLookup(string __0, ref TraitDef __result)
        {
            if (__0 == CurseId) { __result = curse; return false; }
            if (__0 == Mark) { __result = KeeperDark; return false; }
            if (__0 == KeeperBlood.id) { __result = KeeperBlood; return false; }
            return true;
        }
        private static bool EndingLookup(string __0, ref EndingDef __result)
        {
            if (__0 == EndingId) { __result = ending; return false; }
            return true;
        }
        private static object Clone(object o)
        {
            return typeof(object).GetMethod("MemberwiseClone", Flags).Invoke(o, null);
        }
        private static void EventPrefix(ref EventDef __0)
        {
            if (__0 == null || __0.id != "l6666_great_torii" || Eaters.Count == 0) return;
            RegisterBoss();
            __0 = MakeTorii(__0);
        }
        private static EventDef MakeTorii(EventDef originalEvent)
        {
            var ev = (EventDef)Clone(originalEvent);
            ev.text = (ev.text ?? "") + "\n\n" + Line(
                "供品的甜味忽然又回到你舌尖。少女微微側過了頭。",
                "石板乾得發白，只有通向她腳邊的那一列泛著濕光。",
                "空供碟沿著石縫滾了一圈，停在離你一步的地方。",
                "她腳下的影子朝你的方向拉長，越過了一整根石柱。",
                "樑上傳來一聲輕響。少女像是早就知道，遲早會有人走到這裡。");
            var opts = new List<EventOption>();
            foreach (var original in originalEvent.options ?? new EventOption[0])
            {
                var opt = (EventOption)Clone(original);
                if (opt.text != null && opt.text.Contains("轉身離開"))
                {
                    opt.requirement = new Requirement { known = "dtd_not_eaten" };
                    opt.hint = Line("她已經認出偷吃供品的人，無法轉身離開。", "你的影子被她踩住了。吃過供品的人走不了。", "你往回望，來路已被鳥居的影子封住。", "她知道你嚐過供品，腳步聲在背後停了下來。", "供桌前留下的痕跡讓她認出了你，你已無法離開。");
                }
                opts.Add(opt);
            }
            opts.Add(new EventOption {
                text = Line("面對紅衣少女", "在鳥居下迎向她", "站定，直視紅衣少女", "走到紅衣少女面前", "回頭迎上她的目光"), hint = Line("只有吃過墓前供品的人能選擇。", "這條路只為嚐過墓前供品的人敞開。", "她只會回應動過墓前供品的人。", "吃過墓前供品，才會引來她的注視。", "沒有吃過供品的人，無法踏出這一步。"),
                requirement = new Requirement { known = "dtd_eaten" },
                success = new Outcome { text = Line("{actor} 剛想轉身，身後的腳步聲卻停在耳邊。紅衣少女回過頭，鳥居下的光一下子暗了。", "{actor} 踩上最後一塊石板。少女這才轉身，石柱的影子把來路完全蓋住。", "紅衣少女朝 {actor} 看來。她把手抬到唇邊，四周的風聲同時停了。", "{actor} 還沒開口，少女已把一枚空供碟擺回原位。瓷器落在石上的聲音響得像鐘。", "{actor} 向前一步。樑上落下一片紅葉，還沒碰地，少女便站在了面前。"), combat = BossId }
            });
            ev.options = opts.ToArray();
            return ev;
        }
        private static bool MeetsPrefix(object __0, Requirement __1, ref bool __result)
        {
            if (__1 == null) return true;
            if (__1.known == "dtd_eaten") { __result = Eaters.Contains(__0); return false; }
            if (__1.known == "dtd_not_eaten") { __result = !Eaters.Contains(__0); return false; }
            return true;
        }
        private static bool GlobalKnowledgePrefix(string __0, ref bool __result)
        {
            // StartEvent filters Requirement.known globally before Qualified checks each player.
            // These two markers are evaluated per player by MeetsPrefix.
            if (__0 == "dtd_eaten" || __0 == "dtd_not_eaten")
            {
                __result = true;
                return false;
            }
            return true;
        }
        private static void OutcomePrefix(Outcome __0, object __1)
        {
            if (__0 == null || __1 == null) return;
            if (__0.learn == "l6666_a_rice") Eaters.Add(__1);
            if (__0.combat == BossId)
            {
                truce = Tianxuan(__1);
                Acted.Clear();
                ActiveTurns.Clear();
                RegisterBoss();
            }
        }
        private static void EnterPrefix(object __instance, string __0)
        {
            if (__0 == LevelId) return;
            var players = Read(__instance, "players") as IEnumerable;
            leavingLevel = true;
            try
            {
                if (players != null)
                    foreach (var p in players)
                        if (Cursed(p)) Call(__instance, "RemoveTrait", new[] { playerType, typeof(string) }, p, CurseId);
            }
            finally { leavingLevel = false; }
            Eaters.Clear();
            Acted.Clear();
            ActiveTurns.Clear();
            truce = false;
        }
        private static bool RemoveTraitPrefix(string __1, ref string __result)
        {
            if (__1 != CurseId || leavingLevel) return true;
            __result = "";
            return false;
        }
        private static void HpPrefix(object __instance, ref int __0)
        {
            if (IsBoss(__instance))
            {
                int max = (int)Read(__instance, "maxHp");
                __0 = Math.Max(1, max);
            }
        }
        private static void BreakTruce(object s)
        {
            if (!truce) return;
            truce = false;
            Log(s, Line("紅衣少女縮回手。她的眼神變了，鳥居下的黑暗開始湧動。", "她望著方才伸出的手，慢慢收進袖底。石縫裡滲出了暗紅的光。", "她往後退了半步。「……我明白了。」樑下的影子一齊朝你們轉過來。", "少女的目光從娃娃移向武器，像是把剛想起的一個名字咽了回去。", "她垂下眼，把手放回身側。鳥居下忽然響起一聲低沉的悶雷。"));
        }
        private static void DamagePrefix(object __instance, string __0, object __1, out bool __state)
        {
            __state = __1 != null && (bool)Read(__1, "Alive");
            if (__state) TrackKeeperDamage(__instance, __0);
            if (IsBoss(__1))
            {
                BreakTruce(__instance);
                Write(__1, "hp", (int)Read(__1, "maxHp"));
            }
        }
        private static void CombatPostfix(object __instance)
        {
            if (KeeperEnabled) KeeperRuns.GetOrCreateValue(__instance).Fighting = true;
            var enemies = Read(__instance, "enemies") as IEnumerable;
            if (enemies == null) return;
            foreach (var e in enemies)
            {
                if (!IsBoss(e)) continue;
                var mods = Read(e, "mods") as IList;
                if (mods != null) mods.Clear();
                var kinds = Read(e, "modKinds");
                if (kinds != null) kinds.GetType().GetMethod("Clear").Invoke(kinds, null);
                Write(e, "modCount", 0);
                Write(e, "name", "紅衣少女");
            }
        }
        private static bool MusicPrefix(List<EnemyDef> __0, ref string __result)
        {
            if (__0 != null && __0.Any(e => e != null && e.id == BossId))
            {
                __result = "combat_l6666";
                return false;
            }
            return true;
        }
        private static bool ActionPrefix(object __instance, object __0)
        {
            TrackKeeperAction(__instance, __0);
            if (!KeeperSkillAction(__instance, __0)) return false;
            if (!truce || Read(__0, "pendingAction").ToString() != "Attack") return true;
            int index = (int)Read(__0, "pendingTarget");
            var target = Call(__instance, "TargetOrFirst", new[] { typeof(int) }, index);
            if (IsBoss(target)) BreakTruce(__instance);
            return true;
        }
        private static void RollPostfix(object __0, ref int __result)
        {
            if (Cursed(__0)) __result -= 5;
        }
        private static List<object> Alive(object s)
        {
            var list = (IEnumerable)Call(s, "AlivePlayers", Type.EmptyTypes);
            return list.Cast<object>().ToList();
        }
        private static int Die(object s)
        {
            return ((System.Random)Read(s, "rng")).Next(1, 21);
        }
        private static void Change(object s, object p, int hp, int sanity)
        {
            Call(s, "Change", new[] { playerType, typeof(int), typeof(int) }, p, hp, sanity);
        }
        private static void NativeFx(object s, string type, string who, string target, string key, int a = 0, int b = 0, int c = 0, int flags = 0)
        {
            var fxType = GameType("FxType");
            Call(s, "Fx", new[] { fxType, typeof(string), typeof(string), typeof(string), typeof(int), typeof(int), typeof(int), typeof(int) },
                Enum.Parse(fxType, type), who, target, key, a, b, c, flags);
        }
        private static void Strike(object s, object e, EnemyMove move, object p, bool sure, string cue)
        {
            string old = boss.sound;
            try
            {
                boss.sound = cue;
                Call(s, "EnemyStrike", new[] { enemyType, typeof(EnemyMove), playerType, typeof(bool), typeof(bool) },
                    e, move, p, false, sure);
            }
            finally { boss.sound = old; }
        }
        private static bool Check(object s, object p, Attr attr, int dc)
        {
            var r = Call(s, "Check", new[] { playerType, typeof(Attr), typeof(int), typeof(int) }, p, attr, dc, 0);
            return (bool)Read(r, "success");
        }
        private static bool ActPrefix(object __instance, object __0, ref bool __result)
        {
            if (!IsBoss(__0)) return true;
            int round = (int)Read(__instance, "round");
            int previous;
            if (!Acted.TryGetValue(__0, out previous) || previous != round)
            {
                Acted[__0] = round;
                if (truce) Log(__instance, Line("紅衣少女歪著頭看你們，像在努力想起什麼。", "她伸出一隻手，又停在離你很遠的地方。", "「你的聲音……」她說到一半，便只剩衣袖摩擦的聲音。", "她盯著你的袖口，嘴唇動了幾下，終究沒叫出名字。", "她把腳邊的紅葉往旁邊撥了撥，給你留出一步的位置。"));
                else
                {
                    var players = Alive(__instance);
                    int turn;
                    ActiveTurns.TryGetValue(__0, out turn);
                    ActiveTurns[__0] = ++turn;
                    int step = SkillStep(turn);
                    if (step == 0)
                    {
                        Log(__instance, Line("【比黑暗還要再更黑】鳥居的影子覆住了所有人的眼睛。", "【比黑暗還要再更黑】她將五指一攏，黑線從石縫爬上每個人的眼角。", "【比黑暗還要再更黑】紅衣拂過石面，一根根黑線隨即繃緊。", "【比黑暗還要再更黑】你們還看得見彼此的輪廓，卻看不清誰站在哪裡。", "【比黑暗還要再更黑】她指尖一沉，繫住每個人的黑線霎時墜入影中。"));
                        NativeFx(__instance, "Trait", "紅衣少女", "", "dtd_curse");
                        foreach (var p in players)
                            if (!Cursed(p)) Call(__instance, "AddTrait", new[] { playerType, typeof(string) }, p, CurseId);
                    }
                    else if (step == 1 || step == 2)
                    {
                        Log(__instance, Line("【祭聲低語】她的嘴唇沒有動，耳邊卻響起了祭詞。（智力 DC 15）", "【祭聲低語】石柱間傳來壓得很低的祭詞，聲音像貼在耳後。（智力 DC 15）", "【祭聲低語】她閉著嘴。你卻聽見自己的聲音在背誦一段陌生的祭文。（智力 DC 15）", "【祭聲低語】有人在耳邊念出供品的數目，一遍比一遍慢。（智力 DC 15）", "【祭聲低語】她朝鳥居深處側耳，下一刻，那裡的低語鑽進你們腦中。（智力 DC 15）"));
                        foreach (var p in players)
                        {
                            string name = (string)Read(p, "name");
                            NativeFx(__instance, "Attack", "紅衣少女", name, "dtd_whisper");
                            bool ok = Check(__instance, p, Attr.Intelligence, 15);
                            int loss = ok ? 3 : 6;
                            CurseSanityDamage(p, ref loss);
                            int before = (int)Read(p, "sanity");
                            Change(__instance, p, 0, -loss);
                            int actual = Math.Max(0, before - (int)Read(p, "sanity"));
                            Log(__instance, name + (ok ? Line(" 抵住了低語。", " 數著自己的呼吸，撐過了祭詞。", " 緊盯石板的裂縫，守住了思緒。", " 聽見祭詞，卻沒跟著念下去。", " 認出了耳邊聲音的破綻。") : Line(" 聽見了低語。", " 直到祭詞停下，才發現自己也在跟著念。", " 忘記了本來想說的那句話。", " 沒能把祭詞從腦中趕出去。", " 被一段反覆響起的祭詞攪亂思緒。")) + " 理智 -" + actual + "。");
                        }
                    }
                    else if (step == 3)
                    {
                        Log(__instance, Line("【赤祭震波】三道赤黑色波紋接連撞向所有人！", "【赤祭震波】一重接一重，三圈赤浪從她腳下掃過石板！", "【赤祭震波】她一振衣袖，三道暗紅波紋向四方炸開！", "【赤祭震波】鳥居柱腳先後震了三次，三道波紋隨之逼近！", "【赤祭震波】赤光在少女腳邊一連亮起三次，每一次都推開一道震波！"));
                        foreach (var p in players)
                        {
                            for (int i = 0; i < 3 && (bool)Read(p, "Alive"); i++)
                                Strike(__instance, __0, boss.moves[2], p, false, "dtd_wave");
                        }
                    }
                    else if (players.Count > 0)
                    {
                        var p = players.OrderBy(x => (int)Read(x, "sanity")).First();
                        Log(__instance, Line("【十重血祭】十道細小的赤影同時落在 ", "【十重血祭】十顆赤星掠過鳥居，接連直墜在 ", "【十重血祭】十道火尾繞過石柱，接連撞向 ", "【十重血祭】黑紅的星點從十個方向俯衝，接連轟向 ", "【十重血祭】十道赤光在半空折返，逐一擊中 ") + Read(p, "name") + " 身上！");
                        for (int i = 0; i < 10 && (bool)Read(p, "Alive"); i++)
                            Strike(__instance, __0, boss.moves[3], p, true, "dtd_ten");
                        if ((bool)Read(p, "Alive"))
                        {
                            Write(p, "stunned", true);
                            Write(p, "stunText", Line("被十重血祭震得無法動彈", "最後一道赤影落下後，雙腳還使不上力", "被連續撞擊震得一時站不起來", "耳邊仍響著撞擊聲，一時無法行動", "被星火的衝擊壓在原地"));
                        }
                    }
                }
            }
            Call(__instance, "EndEnemyAction", new[] { enemyType }, __0);
            __result = false;
            return false;
        }
        private static bool KnowsPrefix(EnemyDef __0, ref bool __result)
        {
            if (__0 != null && __0.id == BossId) { __result = truce; return false; }
            return true;
        }
        private static int SkillStep(int round) { return round <= 1 ? 0 : (round - 2) % 4 + 1; }
        private static void ExposeBossTactic(object __result)
        {
            if (__result == null) return;
            var known = (List<string>)Read(__result, "knownTactics");
            known.Remove(BossId);
            if (!truce) return;
            var enemies = Read(__result, "enemies") as IEnumerable;
            if (enemies != null && enemies.Cast<object>().Any(e => (string)Read(e, "enemyId") == BossId))
                known.Add(BossId);
        }
        private static void FilterBossTactic(object __0, object __1, out bool __state)
        {
            __state = __0 != null && (__1 == null || !Tianxuan(__1))
                && ((List<string>)Read(__0, "knownTactics")).Remove(BossId);
        }
        private static void RestoreBossTactic(object __0, bool __state)
        {
            if (__state) ((List<string>)Read(__0, "knownTactics")).Add(BossId);
        }
        private static bool PendingActionPrefix() { return pendingEndingServer == null; }
        private static bool PendingTurnPrefix() { return pendingEndingServer == null; }
        private static void ResolvePostfix(object __instance)
        {
            if (!ReferenceEquals(pendingEndingServer, __instance)) return;
            pendingEndingServer = null;
            Call(__instance, "EndGame", new[] { typeof(bool), typeof(string) }, true, EndingId);
        }
        private static bool ValidPrefix(object __instance, object __0, object __1, int __2, string __4, ref bool __result)
        {
            if (__1.ToString() == "Skill")
            {
                var source = SelectedKeeperSource(__0, __4);
                if (source != null)
                {
                    var skill = (SkillDef)Read(source, "skill");
                    __result = !KeeperSkillBlocked(__instance, __0, __4, skill);
                    if (__result && skill.needsTarget)
                    {
                        var enemy = Call(__instance, "TargetOrFirst", new[] { typeof(int) }, __2);
                        __result = enemy != null && (bool)Read(enemy, "Alive");
                    }
                    return false;
                }
            }
            if (__1.ToString() != "Tactic" || !truce) return true;
            var target = Call(__instance, "TargetOrFirst", new[] { typeof(int) }, __2);
            if (IsBoss(target) && !Tianxuan(__0)) { __result = false; return false; }
            return true;
        }
        private static bool TacticPrefix(object __instance, object __0, object __1)
        {
            if (!IsBoss(__1)) return true;
            if (!truce || !Tianxuan(__0)) { Log(__instance, Line("她沒有認出這個聲音。", "她側了側頭，目光從你身上移開。", "你開口時，她把手收回了袖中。", "她望著你，像在等另一個人說話。", "你的聲音傳過石柱，她始終沒有應答。")); return false; }
            bool ok = Check(__instance, __0, Attr.Perception, 15);
            if (ok)
            {
                int scene = ((System.Random)Read(__instance, "rng")).Next(2);
                if (scene == 0)
                {
                    Log(__instance, "天玄把伏魔娃娃扶正，捏著它的手向她揮了兩下。「來，道歉。這次自己講。」少女蹲下，數了數娃娃身上的針。「你每次都叫它道歉，」她笑了一聲，「可它每次都還是跟你回家。」");
                    ending.text = "她把娃娃放在兩人中間，替它撥好歪掉的袖子。鳥居外有人叫天玄回去，她抬起頭，卻沒有跟著催。\n「再坐一下吧？」\n天玄在她身邊坐下。最後一盞燈熄滅時，誰也沒有起身。";
                    ending.after = "最大的鳥居下，多了一個永遠有人坐的位置。";
                }
                else
                {
                    Log(__instance, "天玄把娃娃頂在頭上，原地轉了一圈。「這叫正式登門拜訪。它負責丟臉，我負責收場。」少女伸手接住差點掉下來的娃娃，熟練地避開針尖。「你以前也講過。那次兩個都是你負責。」");
                    ending.text = "她把娃娃塞回天玄懷裡，拉著他的袖口往鳥居更深處走。石柱上刻著兩道並排的記號，其中一道已經被雨磨平。\n「我留了位置給你。」\n天玄用指尖把那道舊痕重新描了一遍。門外的腳步聲漸漸遠去。這次，他沒追上去。";
                    ending.after = "他和她留在了 Level 666.6。";
                }
                pendingEndingServer = __instance;
            }
            else
            {
                Change(__instance, __0, 0, -3);
                Log(__instance, Line(
                    "天玄捏著娃娃的手敲了敲石柱。「開門，查水表。沒有水也查。」少女把耳朵貼上柱子，聽了一會兒。「這裡沒有水。你找錯門了。」理智 −3。",
                    "天玄把娃娃藏到背後，只露出兩根針。「猜猜今天又是誰闖的禍？」她伸手把娃娃轉過來，指著背面。「這個我記得。你是誰？」理智 −3。",
                    "天玄用娃娃的袖口擦了擦石階。「還認得它嗎？這回我有牽繩。」她低頭看著空蕩蕩的地面。「上回也有。上回那條比較長。」她仍沒想起你的名字。理智 −3。",
                    "天玄把娃娃擺成罰站的姿勢。「它認錯了。差你簽名。」她用手指扶正娃娃，又把手縮回袖中。「你把紙拿反了。」她始終沒有抬頭看你。理智 −3。"));
            }
            return false;
        }
        private sealed class CardHealth
        {
            public object view;
            public int hp, max;
        }
        private static void CardsPrefix(object __0, out List<CardHealth> __state)
        {
            __state = new List<CardHealth>();
            if (__0 == null) return;
            var enemies = Read(__0, "enemies") as IEnumerable;
            if (enemies == null) return;
            foreach (var view in enemies)
            {
                if ((string)Read(view, "enemyId") != BossId) continue;
                __state.Add(new CardHealth { view = view, hp = (int)Read(view, "hp"), max = (int)Read(view, "maxHp") });
                int tick = (int)(Time.unscaledTime * 10f);
                int hp = 10000 + (int)((uint)(tick * 1103515245 + 12345) % 90000u);
                Write(view, "hp", hp);
                Write(view, "maxHp", 99999);
            }
        }
        private static void CardsPostfix(object __instance, object __0, List<CardHealth> __state)
        {
            if (!validateOnly) try { UpdateGrain(__instance, __0); VisualCards(__instance, __0); } catch (Exception e) { VisualError(e); }
            if (__state != null)
                foreach (var saved in __state)
                {
                    Write(saved.view, "hp", saved.hp);
                    Write(saved.view, "maxHp", saved.max);
                }
            var seen = new HashSet<int>();
            if (__0 == null) return;
            var views = Read(__0, "enemies") as IList;
            var cards = Read(__instance, "enemyCards") as IList;
            if (views == null || cards == null) return;
            for (int i = 0; i < Math.Min(views.Count, cards.Count); i++)
            {
                if ((string)Read(views[i], "enemyId") != BossId) continue;
                var card = cards[i];
                var bg = Read(card, "bg") as Image;
                var root = Read(card, "root") as RectTransform;
                if (bg == null || root == null) continue;
                bg.color = new Color(0.25f + 0.025f * Mathf.Sin(Time.unscaledTime * 2f), 0.065f, 0.075f, 0.96f);
                var label = Read(card, "name") as Text;
                if (label != null) label.color = new Color(1f, 0.57f, 0.52f);
                int id = root.GetInstanceID();
                seen.Add(id);
                CardDecoration decoration;
                if (!DecoratedCards.TryGetValue(id, out decoration))
                {
                    decoration = new CardDecoration { root = root, bar = Read(card, "hp") };
                    DecoratedCards.Add(id, decoration);
                    for (int edge = 0; edge < 4; edge++)
                    {
                        var go = new GameObject("DTD border", typeof(RectTransform), typeof(Image));
                        decoration.edges.Add(go);
                        var rect = (RectTransform)go.transform;
                        rect.SetParent(root, false);
                        rect.anchorMin = edge == 0 ? new Vector2(0, 1) : edge == 1 ? Vector2.zero : edge == 2 ? Vector2.zero : new Vector2(1, 0);
                        rect.anchorMax = edge == 0 ? Vector2.one : edge == 1 ? new Vector2(1, 0) : edge == 2 ? new Vector2(0, 1) : Vector2.one;
                        rect.offsetMin = Vector2.zero;
                        rect.offsetMax = Vector2.zero;
                        if (edge < 2) { rect.sizeDelta = new Vector2(0, 2); }
                        else { rect.sizeDelta = new Vector2(2, 0); }
                        var image = go.GetComponent<Image>();
                        image.raycastTarget = false;
                        image.color = new Color(0.8f, 0.19f, 0.22f, 0.85f);
                    }
                }
                if (!decoration.active)
                {
                    decoration.active = true;
                    foreach (var edge in decoration.edges) if (edge != null) edge.SetActive(true);
                }
            }
            foreach (var pair in DecoratedCards)
                if (pair.Value.active && !seen.Contains(pair.Key))
                {
                    pair.Value.active = false;
                    foreach (var edge in pair.Value.edges) if (edge != null) edge.SetActive(false);
                }
        }
        private void Update()
        {
            UpdateRitualLabel();
            VisualTick();
            int tick = (int)(Time.unscaledTime * 10f);
            if (tick == lastHealthTick) return;
            lastHealthTick = tick;
            foreach (var card in DecoratedCards.Values)
            {
                if (!card.active || card.root == null || !card.root.gameObject.activeInHierarchy || card.bar == null) continue;
                int hp = 10000 + (int)((uint)(tick * 1103515245 + 12345) % 90000u);
                Call(card.bar, "Set", new[] { typeof(int), typeof(int), typeof(bool) }, hp, 99999, false);
            }
        }
        private static void FirePrefix(object __0)
        {
            if (__0 == null || instance == null) return;
            if (!validateOnly) try { VisualFire(__0); } catch (Exception e) { VisualError(e); }
            string cue = (string)Read(__0, "key");
            int kind = cue == "dtd_curse" ? 0 : cue == "dtd_whisper" ? 1 : cue == "dtd_wave" ? 2 : cue == "dtd_ten" ? 3 : -1;
            if (kind < 0) return;
            Write(__0, "key", boss != null && !string.IsNullOrEmpty(boss.sound) ? boss.sound : "psychic");
            float now = Time.unscaledTime;
            if (lastCue == cue && now - lastCueTime < 0.16f) return;
            lastCue = cue;
            lastCueTime = now;
            instance.StartCoroutine(instance.ShowVisualRitual(kind, (string)Read(__0, "target")));
        }
        private static Sprite Shape(bool ring)
        {
            var existing = ring ? ringSprite : slashSprite;
            if (existing != null) return existing;
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x - 63.5f) / 63.5f, v = (y - 63.5f) / 63.5f;
                    float d = Mathf.Sqrt(u * u + v * v);
                    float alpha;
                    if (ring)
                        alpha = Mathf.Clamp01(1f - Mathf.Abs(d - 0.78f - 0.025f * Mathf.Sin(Mathf.Atan2(v, u) * 12f)) * 23f);
                    else
                        alpha = Mathf.Clamp01(1f - Mathf.Abs(v + 0.28f * u * u) * 11f) * Mathf.Clamp01((1f - Mathf.Abs(u)) * 3f);
                    pixels[y * size + x] = new Color(1, 1, 1, alpha);
                }
            tex.SetPixels(pixels);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            if (ring) ringSprite = sprite; else slashSprite = sprite;
            return sprite;
        }
        private IEnumerator ShowRitual(int kind)
        {
            var canvasObject = new GameObject("Darker ritual effect", typeof(RectTransform), typeof(Canvas));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var root = (RectTransform)canvasObject.transform;
            int count = kind == 3 ? 10 : kind == 2 ? 3 : 2;
            var pieces = new List<Image>();
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Ritual wave", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)go.transform;
                rect.SetParent(root, false);
                rect.anchorMin = rect.anchorMax = new Vector2(0.32f, 0.60f);
                var image = go.GetComponent<Image>();
                image.sprite = Shape(kind != 3);
                image.raycastTarget = false;
                pieces.Add(image);
            }
            float duration = kind == 3 ? 0.9f : 0.75f;
            float start = Time.unscaledTime;
            while (Time.unscaledTime - start < duration)
            {
                float t = (Time.unscaledTime - start) / duration;
                float scale = Mathf.Min(Screen.width * 0.55f, Screen.height * 0.85f);
                for (int i = 0; i < pieces.Count; i++)
                {
                    float delay = i * (kind == 3 ? 0.055f : 0.13f);
                    float p = Mathf.Clamp01((t - delay) / (1f - delay));
                    var image = pieces[i];
                    var rect = image.rectTransform;
                    float size = scale * (0.15f + p * 1.1f);
                    rect.sizeDelta = kind == 3 ? new Vector2(size * 1.5f, size * 0.28f) : new Vector2(size, size);
                    rect.localRotation = Quaternion.Euler(0, 0, kind == 3 ? -55 + i * 12 : i * 17);
                    image.color = new Color(0.95f, 0.08f + 0.15f * (1f - p), 0.13f, Mathf.Sin(p * Mathf.PI) * 0.85f);
                }
                yield return null;
            }
            Destroy(canvasObject);
        }
    }
}
