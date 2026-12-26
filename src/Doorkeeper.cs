using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Backrooms;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DarkerThanDarkness
{
    public sealed partial class Plugin
    {
        private static readonly bool KeeperEnabled = false;
        private const string Keeper = "dtd_doorkeeper", Mark = "dtd_keeper_mark";
        private const string Doll = "dtd_pin_doll", Sheath = "dtd_flesh_sheath";
        private const string Ritual = "dtd_keeper_ritual", Blade = "dtd_ink_blade";
        private const string Seal = "dtd_blade_seal", Dance = "dtd_blade_dance", Finale = "dtd_blade_finale";
        private static KeeperRun visibleRitual;
        private static Text ritualLabel;
        private static Text ritualHpText;
        private static Image ritualCard, ritualHealthFill, ritualHealthLag;
        private static Texture2D ritualAvatarTexture;
        private static readonly CharacterDef KeeperDef = new CharacterDef {
            id = Keeper, name = "閉門者", title = "記得每一扇門的人",
            description = "身分未知。他走過的年月遠超一般人所能想像。曾有一段時間，連世界都快忘了他。他已經不太記得自己的名字，但每一扇由他關上的門，他都記得。",
            attributes = new[] { 2, 2, 2, 2, 3, 1 }, traits = new[] { Mark, "dtd_blood_return" },
            startItems = new[] { Sheath, Doll, Blade }, loadoutPoints = 8, unlockCost = 0, group = "special"
        };
        private static readonly SkillDef MarkSkill = new SkillDef {
            id = Mark, name = "比黑暗還要再更黑", description = "使一名敵人受到的傷害以弱點結算。該敵人倒下時，回復自身已損失理智的半數。",
            needsTarget = true, oncePerCombat = true
        };
        private static readonly TraitDef KeeperDark = new TraitDef {
            id = Mark, name = "黑染化", description = "受到的體力傷害減少 2＋等級÷3（向下取整）。", skill = Mark
        };
        private static readonly TraitDef KeeperBlood = new TraitDef {
            id = "dtd_blood_return", name = "血戰血償", skill = Ritual, description = "戰鬥結束後返還本場實際損失體力及理智的半數，包含獻祭。"
        };
        private static readonly SkillDef RitualSkill = new SkillDef {
            id = Ritual, name = "墨染血祭", oncePerLevel = true,
            description = "獻祭自身後召喚紅衣少女。她最多攻擊五次，對全體敵人造成混沌傷害，並波及其他隊友。每次有一成機會拉起閉門者。"
        };
        private static readonly ItemDef InkBlade = new ItemDef {
            id = Blade, name = "墨染妖刃", slot = ItemSlot.Weapon, damage = 5, durability = 50,
            handedness = Handedness.TwoHanded, weaponType = WeaponType.Melee,
            damageType = DamageType.Blunt, attackAttr = Attr.Charisma, noAttack = true, keepWhenBroken = true,
            skills = new[] { Seal, Dance, Finale },
            description = "無法普通攻擊。每個完整回合未攻擊時累積一層「拔刀」，下一波武器技能每層命中 +2。出鞘時造成黑染化傷害。"
        };
        private static readonly SkillDef[] BladeSkills = {
            new SkillDef { id = Seal, name = "沉重的封印", effect = SkillEffect.StunAttack, needsTarget = true,
                description = "用劍鞘敲打一名敵人。以智力判定命中，造成 1d10＋目前等級的鈍擊傷害。" },
            new SkillDef { id = Dance, name = "墨華亂舞", effect = SkillEffect.DamageAll, oncePerCombat = true,
                description = "扣除目前理智的 50%。對全體敵人橫砍 1＋最大理智÷10 波，每一下造成已扣理智＋智力÷2＋等級的黑染化傷害。每命中一個目標消耗 1 耐久。" },
            new SkillDef { id = Finale, name = "血染終焉", effect = SkillEffect.StunAttack, needsTarget = true, oncePerCombat = true,
                description = "扣除目前理智的 90%。對一名敵人揮砍最大理智÷5 次，每一下造成已扣理智＋等級的黑染化傷害。每命中一次消耗 1 耐久。" }
        };
        private static readonly ItemDef PinDoll = new ItemDef {
            id = Doll, name = "插滿針的巫毒娃娃", slot = ItemSlot.Consumable, combatUse = "插一根針", personal = true, locked = true,
            description = "伏魔娃娃幹了太多壞事，每做一件就多一根針。如今連紅衣少女看見它，都只會先數一數今天多了幾根。使用時向其他隊友借取 1d2 理智，至少為他們保留 1 點。戰鬥外每層一次，戰鬥內不限次。"
        };
        private static readonly ItemDef FleshSheath = new ItemDef {
            id = Sheath, name = "血肉劍鞘", slot = ItemSlot.Waist, personal = true, locked = true,
            description = "裝備時每擊殺一名敵人，墨染妖刃回復 1d3 點耐久，溢出量回復體力。把刀插回去。聽見咀嚼聲的時候，手就可以放開了。"
        };
        private sealed class KeeperRun
        {
            public KeeperRun() { }
            internal readonly Dictionary<object, object> Marks = new Dictionary<object, object>();
            internal readonly Dictionary<object, int[]> Loss = new Dictionary<object, int[]>();
            internal readonly Dictionary<object, int> DollFloors = new Dictionary<object, int>();
            internal readonly Dictionary<object, int> RitualFloors = new Dictionary<object, int>();
            internal object Summoner;
            internal int RitualRound, AttacksLeft;
            internal bool ChaosStrike;
            internal string ChaosAttacker;
            internal readonly Dictionary<object, DrawCharge> DrawCharges = new Dictionary<object, DrawCharge>();
            internal object BladeTarget;
            internal string BladeAttacker;
            internal bool Fighting;
        }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, KeeperRun> KeeperRuns =
            new System.Runtime.CompilerServices.ConditionalWeakTable<object, KeeperRun>();
        private static bool IsKeeper(object p) { return KeeperEnabled && p != null && (string)Read(p, "character") == Keeper; }
        private static void InstallKeeper()
        {
            var items = (IDictionary)Read(GameType("Items"), "byId");
            items[Doll] = PinDoll;
            items[Sheath] = FleshSheath;
            items[Blade] = InkBlade;
        }
        private static void KeeperHooks()
        {
            Hook(Method(contentType, "Character", typeof(string)), null, "AddKeeperLookup");
            Hook(Method(contentType, "get_ListedCharacters"), null, "AddKeeperToListedCharacters");
            var picker = Method(GameType("GameUI"), "BuildPicker", typeof(UnityEngine.Transform));
            if (!validateOnly)
                harmony.Patch(picker, transpiler: new HarmonyMethod(Method(typeof(Plugin), "UsePickerCharacters", typeof(IEnumerable<CodeInstruction>))));
            Hook(Method(contentType, "Skill", typeof(string)), null, "AddKeeperSkillLookup");
            Hook(Method(contentType, "CombatOnly", typeof(ItemDef)), "KeeperItemAvailability");
            Hook(Method(GameType("GameUI"), "RefreshPicker"), "EnsurePickerProfile");
            Hook(Method(GameType("GameUI"), "RenderParty", GameType("GameSnapshot")), null, "RenderKeeperParty");
            ServerHook("CombatFinished", Type.EmptyTypes, "KeeperCombatFinished");
            ServerHook("CheckCasualties", Type.EmptyTypes, "KeeperCasualties");
            ServerHook("LnyRoundStart", Type.EmptyTypes, "RitualTurn");
            ServerHook("UseItem", new[] { playerType, typeof(int), playerType }, "KeeperItem");
            ServerHook("DropItem", new[] { playerType, typeof(int) }, "KeeperDrop");
            ServerHook("Change", new[] { playerType, typeof(int), typeof(int) }, "KeeperChange", "KeeperChanged");
            ServerHook("EndCombat", new[] { typeof(bool) }, "KeeperEnd");
            ServerHook("SqAffinity", new[] { typeof(string), enemyType, typeof(DamageType) }, "KeeperAffinity");
            ServerHook("AdvanceTurn", Type.EmptyTypes, null, "DrawChargesAfterTurn");
        }
        private static void EnsurePickerProfile(object __instance)
        {
            var game = Read(__instance, "game");
            var profile = game == null ? null : Read(game, "Profile");
            EnsureCharacterUnlockList(profile);
        }
        private static void EnsureCharacterUnlockList(object profile)
        {
            if (profile != null && Read(profile, "unlockedCharacters") == null)
                Write(profile, "unlockedCharacters", new List<string>());
        }
        private static bool KeeperItemAvailability(ItemDef __0, ref bool __result)
        {
            if (__0 == null || __0.id != Doll) return true;
            __result = false;
            return false;
        }
        private static void AddKeeperLookup(string __0, ref CharacterDef __result)
        {
            if (__0 == Keeper) __result = KeeperDef;
        }
        private static void AddKeeperToListedCharacters(ref IEnumerable<CharacterDef> __result)
        {
            __result = __result.Concat(new[] { KeeperDef });
        }
        private static CharacterDef[] PickerCharacters()
        {
            return ((CharacterDef[])Read(contentType, "Characters"))
                .Where(character => character != null && !string.IsNullOrEmpty(character.id) && character.id != Keeper)
                .Concat(new[] { KeeperDef }).ToArray();
        }
        private static IEnumerable<CodeInstruction> UsePickerCharacters(IEnumerable<CodeInstruction> instructions)
        {
            var catalog = (FieldInfo)Member(contentType, "Characters");
            var replacement = Method(typeof(Plugin), "PickerCharacters");
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldsfld && catalog.Equals(instruction.operand))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                }
                yield return instruction;
            }
        }
        private static bool KeeperSkillLookup(string __0, ref SkillDef __result)
        {
            __result = __0 == Mark ? MarkSkill : __0 == Ritual ? RitualSkill : BladeSkills.FirstOrDefault(skill => skill.id == __0);
            return __result == null;
        }
        private static void AddKeeperSkillLookup(string __0, ref SkillDef __result)
        {
            SkillDef custom = null;
            if (!KeeperSkillLookup(__0, ref custom)) __result = custom;
        }
        private static bool InKeeperCombat(object server)
        {
            return Read(server, "phase").ToString() == "Combat";
        }
        private static object SelectedKeeperSource(object player, string key)
        {
            if (!IsKeeper(player) || string.IsNullOrEmpty(key)) return null;
            var skills = Read(player, "Skills") as IEnumerable;
            if (skills == null) return null;
            foreach (var source in skills)
            {
                if (!string.Equals((string)Read(source, "key"), key, StringComparison.Ordinal)) continue;
                var skill = Read(source, "skill") as SkillDef;
                return skill != null && (skill.id == Mark || skill.id == Ritual || IsBladeSkill(skill.id)) ? source : null;
            }
            return null;
        }
        private static bool KeeperSkillAction(object __instance, object __0)
        {
            if (!InKeeperCombat(__instance) || Read(__0, "pendingAction").ToString() != "Skill") return true;
            string key = (string)Read(__0, "pendingKey");
            var source = SelectedKeeperSource(__0, key);
            if (source == null) return true;
            int targetIndex = (int)Read(__0, "pendingTarget");
            var skill = (SkillDef)Read(source, "skill");
            if (KeeperSkillBlocked(__instance, __0, key, skill))
            {
                Log(__instance, "【" + skill.name + "】這次無法發動。");
                return false;
            }
            if (skill != null && IsBladeSkill(skill.id)) { UseInkBlade(__instance, __0, source, targetIndex, skill); return false; }
            if (skill != null && skill.id == Ritual) { StartKeeperRitual(__instance, __0, key); return false; }
            if (skill == null || skill.id != Mark) return true;
            if (!IsKeeper(__0)) return false;
            var used = (ICollection<string>)Read(__0, "usedSkills");
            if (used.Contains(Mark)) return false;
            var target = Call(__instance, "TargetOrFirst", new[] { typeof(int) }, targetIndex);
            if (target == null || !(bool)Read(target, "Alive")) { Log(__instance, "【比黑暗還要再更黑】目標已離場。"); return false; }
            KeeperRuns.GetOrCreateValue(__instance).Marks[target] = __0;
            used.Add(Mark);
            used.Add(key);
            Log(__instance, "【比黑暗還要再更黑】「" + Read(target, "name") + "」被附上黑染化標記。受到的傷害以弱點結算。");
            Log(__instance, Line("「不是所有實體都配得上這項詛咒。」閉門者敲了敲空氣，敵人的影子慢了一拍。", "閉門者把手搭在一扇看不見的門上。門後的黑暗沿著敵人的影子爬了過去。", "「這次輪到你在門外等。」閉門者放下手，敵人的影子卻沒有跟著動。"));
            return false;
        }
        private static bool KeeperSkillBlocked(object server, object player, string key, SkillDef skill)
        {
            if (!InKeeperCombat(server) || !(bool)Read(player, "Alive")) return true;
            var used = (ICollection<string>)Read(player, "usedSkills");
            if (skill.oncePerCombat && (used.Contains(skill.id) || used.Contains(key))) return true;
            if (skill.id == Ritual)
            {
                var run = KeeperRuns.GetOrCreateValue(server);
                int floor = (int)Read(server, "levelsVisited"), previous;
                return run.Summoner != null || (run.RitualFloors.TryGetValue(player, out previous) && previous == floor);
            }
            if (!IsBladeSkill(skill.id)) return false;
            var blade = EquippedInkBlade(player);
            return blade == null || (skill.id != Seal && (int)Read(blade, "uses") <= 0);
        }
        private sealed class DrawCharge
        {
            internal int Round, Stacks;
            internal bool Attacked;
        }
        private static bool IsBladeSkill(string id) { return id == Seal || id == Dance || id == Finale; }
        private static object EquippedInkBlade(object player)
        {
            return ((IEnumerable)Read(player, "equipment")).Cast<object>()
                .FirstOrDefault(item => item != null && (string)Read(item, "id") == Blade);
        }
        private static DrawCharge TrackBladeRound(object server, object player, KeeperRun run)
        {
            int round = (int)Read(server, "round");
            DrawCharge charge;
            if (!run.DrawCharges.TryGetValue(player, out charge))
                run.DrawCharges[player] = charge = new DrawCharge { Round = round };
            if (charge.Round < round)
            {
                if (!charge.Attacked && EquippedInkBlade(player) != null && (bool)Read(player, "Alive"))
                {
                    charge.Stacks++;
                    Log(server, Read(player, "name") + "按住劍柄。「拔刀」累積至 " + charge.Stacks + " 層。");
                }
                charge.Round = round;
                charge.Attacked = false;
            }
            return charge;
        }
        private static void DrawChargesAfterTurn(object __instance)
        {
            UpdateDrawCharges(__instance);
        }
        private static void UpdateDrawCharges(object server)
        {
            KeeperRun run;
            if (!KeeperRuns.TryGetValue(server, out run) || !run.Fighting) return;
            foreach (var player in Alive(server))
                if (IsKeeper(player) && EquippedInkBlade(player) != null) TrackBladeRound(server, player, run);
        }
        private static void TrackKeeperAction(object server, object player)
        {
            if (!IsKeeper(player)) return;
            KeeperRun run;
            if (!KeeperRuns.TryGetValue(server, out run) || !run.Fighting) return;
            var charge = TrackBladeRound(server, player, run);
            if (Read(player, "pendingAction").ToString() == "Attack") charge.Attacked = true;
        }
        private static void TrackKeeperDamage(object server, string attacker)
        {
            KeeperRun run;
            if (string.IsNullOrEmpty(attacker) || !KeeperRuns.TryGetValue(server, out run) || !run.Fighting || run.ChaosStrike) return;
            foreach (var player in Alive(server))
            {
                if (!IsKeeper(player) || !string.Equals((string)Read(player, "name"), attacker, StringComparison.Ordinal)) continue;
                TrackBladeRound(server, player, run).Attacked = true;
                break;
            }
        }
        private static void UseInkBlade(object server, object player, object source, int targetIndex, SkillDef skill)
        {
            object blade = IsKeeper(player) ? EquippedInkBlade(player) : null;
            if (blade == null) return;
            var run = KeeperRuns.GetOrCreateValue(server);
            if (!run.Fighting) return;
            bool drawn = skill.id != Seal;
            if (drawn && (int)Read(blade, "uses") <= 0) { Log(server, "刀刃已經崩損，沒辦法出鞘。"); return; }
            var used = (ICollection<string>)Read(player, "usedSkills");
            string key = (string)Read(source, "key");
            if (drawn && used.Contains(skill.id)) return;
            var targets = new List<object>();
            if (skill.id == Dance)
                targets.AddRange(((IEnumerable)Read(server, "enemies")).Cast<object>().Where(e => (bool)Read(e, "Alive")));
            else
            {
                var target = Call(server, "TargetOrFirst", new[] { typeof(int) }, targetIndex);
                if (target != null && (bool)Read(target, "Alive")) targets.Add(target);
            }
            if (targets.Count == 0) return;
            var charge = TrackBladeRound(server, player, run);
            int drawBonus = charge.Stacks * 2;
            charge.Stacks = 0;
            charge.Attacked = true;
            int level = (int)Read(player, "level");
            int levelBonus = Math.Max(0, level - 1);
            int maxSanity = (int)Read(player, "maxSanity");
            var attrs = (int[])Read(player, "attributes");
            int intelligence = attrs[(int)Attr.Intelligence];
            int hitStat = attrs[(int)(drawn ? Attr.Charisma : Attr.Intelligence)];
            int paid = 0;
            if (drawn)
            {
                used.Add(skill.id);
                if (!string.IsNullOrEmpty(key) && key != skill.id) used.Add(key);
                int before = (int)Read(player, "sanity");
                int cost = (int)((long)before * (skill.id == Dance ? 50 : 90) / 100);
                Change(server, player, 0, -cost);
                paid = Math.Max(0, before - (int)Read(player, "sanity"));
            }
            int waves = skill.id == Dance ? 1 + maxSanity / 10 : skill.id == Finale ? maxSanity / 5 : 1;
            string attacker = (string)Read(player, "name");
            var rng = (System.Random)Read(server, "rng");
            Log(server, "【" + skill.name + "】" + (drawn ? "理智 −" + paid + "，刀刃出鞘。" : "閉門者抬起劍鞘，朝對方敲了下去。") +
                (drawBonus > 0 ? " 首波命中 +" + drawBonus + "。" : ""));
            for (int wave = 0; wave < waves && run.Fighting; wave++)
            {
                if (!targets.Any(e => (bool)Read(e, "Alive"))) break;
                Log(server, "【" + skill.name + "】第 " + (wave + 1) + "／" + waves + " 波，判定 " + targets.Count(e => (bool)Read(e, "Alive")) + " 名敵人。");
                foreach (var enemy in targets)
                {
                    if (!run.Fighting || !(bool)Read(enemy, "Alive")) continue;
                    int durability = (int)Read(blade, "uses");
                    if (drawn && durability <= 0) { Log(server, "墨染妖刃耐久耗盡，停止揮砍。"); return; }
                    int cursePenalty = Cursed(player) ? 5 : 0;
                    int roll = (int)Call(server, "AttackRoll", new[] { playerType }, player) + cursePenalty;
                    int waveBonus = wave == 0 ? drawBonus : 0;
                    int bonus = hitStat + levelBonus + waveBonus - cursePenalty;
                    int total = roll + bonus;
                    int armor = (int)Read(enemy, "ArmorClass");
                    string enemyName = (string)Read(enemy, "name");
                    bool hit = roll >= 20 || (roll > 1 && total >= armor);
                    Log(server, "〔" + skill.name + "｜" + enemyName + " 防禦 " + armor + "〕" + attacker +
                        " 擲出 1d20 " + Signed(bonus) + " → " + roll + " " + Signed(bonus) + " = " + total +
                        "（" + (drawn ? "魅力 " : "智力 ") + hitStat + "，等級 +" + levelBonus +
                        (waveBonus == 0 ? "" : "，拔刀 +" + waveBonus) +
                        (cursePenalty == 0 ? "" : "，詛咒 −" + cursePenalty) + "）→ " + (hit ? "命中！" : "未命中。"));
                    if (!hit)
                    {
                        continue;
                    }
                    int attackBase = drawn ? paid : rng.Next(1, 11);
                    int intellectBonus = skill.id == Dance ? intelligence / 2 : 0;
                    int damage = attackBase + level + intellectBonus + levelBonus;
                    Log(server, (drawn ? "黑染化基礎傷害 " + paid + "（已扣理智）" : "鈍擊傷害 1d10 → " + attackBase)
                        + " + " + level + "（技能等級項）" + (intellectBonus == 0 ? "" : " + " + intellectBonus + "（智力÷2）")
                        + " + " + levelBonus + "（等級加成）= " + damage + (drawn ? "。耐久 " + durability + " → " + (durability - 1) + "。" : "。"));
                    if (drawn) Write(blade, "uses", durability - 1);
                    run.BladeTarget = drawn ? enemy : null;
                    run.BladeAttacker = drawn ? attacker : null;
                    try
                    {
                        Call(server, "DamageEnemy", new[] { typeof(string), enemyType, typeof(int), typeof(string), typeof(string), typeof(bool), typeof(DamageType?), typeof(bool), GameType("ItemInstance"), typeof(bool) },
                            attacker, enemy, damage, skill.name + (drawn ? "・黑染化" : ""), "psychic", false,
                            (DamageType?)(drawn ? DamageType.Space : DamageType.Blunt), !drawn, blade, false);
                    }
                    finally { run.BladeTarget = null; run.BladeAttacker = null; }
                }
            }
        }
        private static string Signed(int value) { return value >= 0 ? "+ " + value : "− " + -(long)value; }
        private static bool KeeperAffinity(object __instance, string __0, object __1, ref float __result)
        {
            KeeperRun run;
            if (!KeeperRuns.TryGetValue(__instance, out run)) return true;
            if (run.Marks.ContainsKey(__1)) { __result = 1.5f; return false; }
            if (ReferenceEquals(run.BladeTarget, __1) && run.BladeAttacker == __0)
            {
                var targetDef = (EnemyDef)Read(__1, "def");
                var modifiers = Read(__1, "modKinds") as ICollection<string>;
                __result = targetDef.lightHurts || (modifiers != null && modifiers.Contains("blackened")) ? .5f
                    : targetDef.physicalResist ? 1.5f : 1f;
                return false;
            }
            if (!run.ChaosStrike || __0 != run.ChaosAttacker) return true;
            var kinds = Read(__1, "modKinds") as ICollection<string>;
            var def = (EnemyDef)Read(__1, "def");
            __result = (kinds != null && kinds.Contains("blackened")) || def.physicalResist ? 1f : 1.5f;
            return false;
        }
        private static void KeeperDeath(object __instance, string __0, object __1, bool __state)
        {
            if (!__state || (bool)Read(__1, "Alive")) return;
            var killer = ((IEnumerable)Read(__instance, "players")).Cast<object>()
                .FirstOrDefault(p => IsKeeper(p) && (string)Read(p, "name") == __0);
            if (killer != null) RepairInkBlade(__instance, killer);
            KeeperRun run;
            object owner;
            if (!KeeperRuns.TryGetValue(__instance, out run) || !run.Marks.TryGetValue(__1, out owner) || (bool)Read(__1, "Alive")) return;
            run.Marks.Remove(__1);
            if ((bool)Read(owner, "Alive")) Change(__instance, owner, 0, ((int)Read(owner, "maxSanity") - (int)Read(owner, "sanity")) / 2);
        }
        private static void RepairInkBlade(object server, object player)
        {
            var equipment = ((IEnumerable)Read(player, "equipment")).Cast<object>().Where(x => x != null).ToArray();
            if (!equipment.Any(x => (string)Read(x, "id") == Sheath)) return;
            var blade = equipment.Concat(((IEnumerable)Read(player, "inventory")).Cast<object>())
                .FirstOrDefault(x => x != null && (string)Read(x, "id") == Blade);
            if (blade == null) return;
            int roll = ((System.Random)Read(server, "rng")).Next(1, 4);
            int before = (int)Read(blade, "uses");
            int repair = Math.Min(roll, Math.Max(0, InkBlade.durability - before));
            Write(blade, "uses", before + repair);
            if (repair < roll) Change(server, player, roll - repair, 0);
            Log(server, "血肉劍鞘收攏了刀刃。耐久 +" + repair + "，溢出體力 +" + (roll - repair) + "。");
        }
        private static void StartKeeperRitual(object server, object player, string key)
        {
            if (!IsKeeper(player) || !InKeeperCombat(server) || !(bool)Read(player, "Alive")) return;
            var run = KeeperRuns.GetOrCreateValue(server);
            if (!run.Fighting || run.Summoner != null)
            {
                Log(server, "門已經開著了。");
                return;
            }
            int floor = (int)Read(server, "levelsVisited"), used;
            if (run.RitualFloors.TryGetValue(player, out used) && floor == used) return;
            run.RitualFloors[player] = floor;
            ((ICollection<string>)Read(player, "levelSkills")).Add(Ritual);
            ((ICollection<string>)Read(player, "levelSkills")).Add(key);
            run.Summoner = player;
            visibleRitual = run;
            run.AttacksLeft = 5;
            run.RitualRound = (int)Read(server, "round");
            int paid = (int)Read(player, "hp");
            int[] loss;
            if (!run.Loss.TryGetValue(player, out loss)) run.Loss[player] = loss = new int[2];
            Write(player, "hp", 0);
            loss[0] += paid;
            Log(server, "閉門者的手垂了下去。門卻從另一側被推開了。紅衣少女走進戰場。");
            Log(server, "紅衣少女將在接下來五個回合各攻擊一次。");
        }
        private static void RitualTurn(object __instance)
        {
            if (!InKeeperCombat(__instance)) return;
            KeeperRun run;
            if (!KeeperRuns.TryGetValue(__instance, out run) || !run.Fighting || run.Summoner == null) return;
            int round = (int)Read(__instance, "round");
            if (!BeginRitualRound(run, round)) return;
            KeeperRitualAttack(__instance, run);
        }
        private static bool BeginRitualRound(KeeperRun run, int round)
        {
            if (run.AttacksLeft <= 0 || round <= run.RitualRound) return false;
            run.RitualRound = round;
            return true;
        }
        private static void KeeperRitualAttack(object server, KeeperRun run)
        {
            object owner = run.Summoner;
            if (!InKeeperCombat(server) || owner == null || run.AttacksLeft <= 0) return;
            run.AttacksLeft--;
            int intelligence = ((int[])Read(owner, "attributes"))[(int)Attr.Intelligence];
            int amount = intelligence + (int)Read(owner, "level") + (int)Read(server, "levelsVisited");
            Log(server, Line("紅衣少女跨過門檻。所有影子都朝她倒去。", "她抖了抖袖口。從布料落下來的黑色比血還重。", "紅衣少女抬起手，石板上的影子沿著裂縫翻了過來。"));
            var enemies = ((IEnumerable)Read(server, "enemies")).Cast<object>().Where(e => (bool)Read(e, "Alive")).ToArray();
            Log(server, "【墨染血祭】紅衣少女對 " + enemies.Length + " 名敵人施放混沌衝擊，基礎傷害 " + amount + "。");
            try
            {
                run.ChaosStrike = true;
                run.ChaosAttacker = (string)Read(owner, "name");
                foreach (var enemy in enemies)
                {
                    if (!run.Fighting || !(bool)Read(enemy, "Alive")) continue;
                    int before = (int)Read(enemy, "hp");
                    Call(server, "DamageEnemy", new[] { typeof(string), enemyType, typeof(int), typeof(string), typeof(string), typeof(bool), typeof(DamageType?), typeof(bool), GameType("ItemInstance"), typeof(bool) },
                        run.ChaosAttacker, enemy, amount, "紅衣少女・混沌傷害", "psychic", false, (DamageType?)DamageType.Space, false, null, false);
                    int after = (int)Read(enemy, "hp");
                    Log(server, "紅衣少女擊中「" + Read(enemy, "name") + "」，體力 −" + Math.Max(0, before - after) + "，剩餘 " + after + "。");
                }
            }
            finally { run.ChaosStrike = false; run.ChaosAttacker = null; }
            if (!run.Fighting) return;
            foreach (var ally in Alive(server))
                if (!ReferenceEquals(ally, owner))
                {
                    int before = (int)Read(ally, "hp");
                    Change(server, ally, -Math.Max(0, intelligence), 0);
                    Log(server, Read(ally, "name") + " 被紅衣少女的衝擊波及，體力 −" + Math.Max(0, before - (int)Read(ally, "hp")) + "。");
                }
            if (((System.Random)Read(server, "rng")).Next(10) == 0 && !(bool)Read(owner, "Alive"))
            {
                Write(owner, "hp", 1);
                Log(server, "紅衣少女蹲下，拉了拉閉門者的衣袖。「你說過，這次會等我。」");
            }
            if (run.AttacksLeft == 0)
            {
                run.Summoner = null;
                Log(server, "紅衣少女退回門後。門留了一條縫，直到影子重新落回地上。");
            }
        }
        // A sacrificed player may be the last living party member. Let the
        // summon finish its scheduled rounds before the native wipe check.
        private static bool RitualStillFighting(object server)
        {
            KeeperRun run;
            return InKeeperCombat(server) && KeeperRuns.TryGetValue(server, out run)
                && run.Fighting && run.Summoner != null && run.AttacksLeft > 0;
        }
        private static bool KeeperCombatFinished(object __instance, ref bool __result)
        {
            if (!RitualStillFighting(__instance) || Alive(__instance).Count != 0) return true;
            var enemies = ((IEnumerable)Read(__instance, "enemies")).Cast<object>();
            if (!enemies.Any(e => (bool)Read(e, "Alive"))) return true;
            __result = false;
            return false;
        }
        private static bool KeeperCasualties(object __instance, ref bool __result)
        {
            if (!RitualStillFighting(__instance) || Alive(__instance).Count != 0) return true;
            __result = false;
            return false;
        }
        private static string InventoryId(object player, int index)
        {
            var bag = (IList)Read(player, "inventory");
            return index >= 0 && index < bag.Count && bag[index] != null ? (string)Read(bag[index], "id") : null;
        }
        private static bool KeeperDrop(object __0, int __1)
        {
            var id = InventoryId(__0, __1);
            return id != Doll && id != Sheath;
        }
        private static bool KeeperItem(object __instance, object __0, int __1)
        {
            if (InventoryId(__0, __1) != Doll) return true;
            if (!IsKeeper(__0)) return false;
            var run = KeeperRuns.GetOrCreateValue(__instance);
            int floor = (int)Read(__instance, "levelsVisited"), used;
            if (!run.Fighting && run.DollFloors.TryGetValue(__0, out used) && floor == used)
            {
                Log(__instance, "這一層已經插過一針了。娃娃把臉埋進衣袖裡。");
                return false;
            }
            if (!run.Fighting) run.DollFloors[__0] = floor;
            var rng = (System.Random)Read(__instance, "rng");
            int gained = 0;
            foreach (var ally in Alive(__instance))
            {
                if (ReferenceEquals(ally, __0)) continue;
                int before = (int)Read(ally, "sanity");
                Change(__instance, ally, 0, -Math.Min(rng.Next(1, 3), Math.Max(0, before - 1)));
                gained += Math.Max(0, before - (int)Read(ally, "sanity"));
            }
            Change(__instance, __0, 0, gained);
            Log(__instance, Line("又插了一針。伏魔娃娃假裝這次的壞事跟它無關。", "娃娃扭了一下。紅衣少女若在場，大概連頭也懶得抬。", "閉門者往舊針旁邊補了一根。「你自己數。別裝作不記得。」"));
            return false;
        }
        private static void KeeperChange(object __0, ref int __1, out int[] __state)
        {
            __state = null;
            if (!IsKeeper(__0)) return;
            __state = new[] { (int)Read(__0, "hp"), (int)Read(__0, "sanity") };
            if (__1 < 0) __1 = Math.Min(0, __1 + 2 + (int)Read(__0, "level") / 3);
        }
        private static void KeeperChanged(object __instance, object __0, int[] __state)
        {
            KeeperRun run;
            if (__state == null || !KeeperRuns.TryGetValue(__instance, out run) || !run.Fighting) return;
            int[] loss;
            if (!run.Loss.TryGetValue(__0, out loss)) run.Loss[__0] = loss = new int[2];
            loss[0] += Math.Max(0, __state[0] - (int)Read(__0, "hp"));
            loss[1] += Math.Max(0, __state[1] - (int)Read(__0, "sanity"));
        }
        private static bool KeeperEnd(object __instance, bool __0)
        {
            KeeperRun run;
            if (!KeeperRuns.TryGetValue(__instance, out run)) return true;
            if (run.Summoner != null) Log(__instance, "戰鬥結束，紅衣少女回到門後。");
            run.Fighting = false;
            run.Summoner = null;
            run.AttacksLeft = 0;
            if (ReferenceEquals(visibleRitual, run)) visibleRitual = null;
            foreach (var entry in run.Loss)
                if ((bool)Read(entry.Key, "Alive")) Change(__instance, entry.Key, entry.Value[0] / 2, entry.Value[1] / 2);
            run.Loss.Clear();
            run.Marks.Clear();
            run.DrawCharges.Clear();
            return true;
        }
        // Copy the game's PartyCard hierarchy so layout, fonts, bars and rounded
        // panels stay consistent with players who join during a run.
        private static T CopyCardComponent<T>(RectTransform source, RectTransform copy, T component) where T : Component
        {
            if (component == null) return null;
            var indices = new Stack<int>();
            Transform node = component.transform;
            while (node != source && node != null)
            {
                indices.Push(node.GetSiblingIndex());
                node = node.parent;
            }
            if (node != source) return null;
            node = copy;
            while (indices.Count > 0) node = node.GetChild(indices.Pop());
            return node.GetComponent<T>();
        }
        private static void RenderKeeperParty(object __instance, object __0)
        {
            UpdateGrain(__instance, __0);
            if (__0 == null || Read(__0, "phase").ToString() != "Combat" ||
                visibleRitual == null || !visibleRitual.Fighting || visibleRitual.Summoner == null)
            {
                if (ritualCard != null) ritualCard.gameObject.SetActive(false);
                return;
            }
            var cards = Read(__instance, "partyCards") as IList;
            if (cards == null) return;
            object card = null;
            RectTransform root = null;
            foreach (var candidate in cards)
            {
                var rect = Read(candidate, "root") as RectTransform;
                if (rect != null && rect.gameObject.activeInHierarchy) { card = candidate; root = rect; }
            }
            if (root == null) return;
            if (ritualCard == null || ritualCard.transform.parent != root.parent)
            {
                if (ritualCard != null) UnityEngine.Object.Destroy(ritualCard.gameObject);
                var hp = Read(card, "hp");
                var sourceFill = Read(hp, "fill") as Image;
                var sourceLabel = Read(hp, "label") as Text;
                var sourceAvatar = Read(card, "avatar") as RawImage;
                var sourceName = Read(card, "name") as Text;
                var clone = UnityEngine.Object.Instantiate(root.gameObject, root.parent, false);
                clone.name = "Red Girl - summoned ally";
                var copy = (RectTransform)clone.transform;
                ritualCard = clone.GetComponent<Image>();
                ritualLabel = CopyCardComponent(root, copy, sourceName);
                ritualHpText = CopyCardComponent(root, copy, sourceLabel);
                ritualHealthFill = CopyCardComponent(root, copy, sourceFill);
                ritualHealthLag = CopyCardComponent(root, copy, Read(hp, "lag") as Image);
                var avatar = CopyCardComponent(root, copy, sourceAvatar);
                if (ritualCard == null || ritualLabel == null || ritualHpText == null || ritualHealthFill == null || avatar == null)
                {
                    UnityEngine.Object.Destroy(clone);
                    ritualCard = null;
                    return;
                }
                // Keep only the native avatar, name and health bar branches.
                var keep = new List<Transform> { ritualLabel.transform, avatar.transform,
                    ritualHealthFill.transform, ritualHpText.transform };
                for (int i = 0; i < copy.childCount; i++)
                {
                    var child = copy.GetChild(i);
                    bool used = keep.Any(t => t == child || t.IsChildOf(child));
                    child.gameObject.SetActive(used);
                }
                foreach (var t in keep)
                    for (var n = t; n != copy; n = n.parent) n.gameObject.SetActive(true);
                avatar.texture = RitualAvatar();
                avatar.color = Color.white;
                ritualCard.color = new Color(.34f, .12f, .16f, .99f);
                ritualLabel.color = new Color(1f, .69f, .69f);
                ritualHpText.color = Color.white;
                ritualHealthFill.color = new Color(.76f, .19f, .25f);
                clone.SetActive(true);
            }
            ritualCard.transform.SetAsLastSibling();
            ritualCard.gameObject.SetActive(true);
            UpdateRitualLabel();
        }
        private static Texture2D RitualAvatar()
        {
            if (ritualAvatarTexture != null) return ritualAvatarTexture;
            const int size = 64;
            ritualAvatarTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2 - 1, v = (y + .5f) / size * 2 - 1;
                float radius = u * u + v * v;
                bool head = u * u + (v - .23f) * (v - .23f) < .14f;
                bool shoulders = u * u + (v + .74f) * (v + .74f) < .49f;
                pixels[y * size + x] = radius > 1 ? new Color32(0, 0, 0, 0) :
                    head || shoulders ? new Color32(19, 6, 12, 255) : new Color32(125, 28, 44, 255);
            }
            ritualAvatarTexture.SetPixels32(pixels);
            ritualAvatarTexture.Apply(false, true);
            return ritualAvatarTexture;
        }
        private static void UpdateRitualLabel()
        {
            if (ritualCard == null || !ritualCard.gameObject.activeSelf) return;
            if (visibleRitual == null || !visibleRitual.Fighting || visibleRitual.Summoner == null)
            {
                ritualCard.gameObject.SetActive(false);
                return;
            }
            int tick = (int)(Time.unscaledTime * 10);
            int hp = 10000 + (int)((uint)(tick * 1103515245 + 12345) % 90000u);
            ritualLabel.text = "紅衣少女    剩餘 " + visibleRitual.AttacksLeft + " 回合";
            ritualHpText.text = hp + "/99999";
            float fraction = hp / 99999f;
            ritualHealthFill.rectTransform.anchorMax = new Vector2(fraction, 1);
            if (ritualHealthLag != null) ritualHealthLag.rectTransform.anchorMax = new Vector2(fraction, 1);
        }
        private static void UpdateGrain(object __instance, object __0)
        {
            if (__0 == null) return;
            var backdrop = Read(__instance, "backdrop");
            if (backdrop == null) return;
            var grain = Read(backdrop, "grain") as RawImage;
            if (grain == null) return;
            bool hide = (string)Read(__0, "levelId") == LevelId;
            if (hide && grain.enabled) { grain.enabled = false; disabledGrain = grain; }
            if (!hide && disabledGrain != null) { disabledGrain.enabled = true; disabledGrain = null; }
        }
        private static RawImage disabledGrain;
    }
}

