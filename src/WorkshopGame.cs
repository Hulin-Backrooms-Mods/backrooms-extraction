using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BackroomsWorkshop
{
    internal static class Game
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();
        private static readonly Dictionary<Type, Dictionary<string, MemberInfo>> members = new Dictionary<Type, Dictionary<string, MemberInfo>>();

        internal static Type TypeOf(string name)
        {
            Type type;
            if (!types.TryGetValue(name, out type))
            {
                type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(assembly => assembly.GetType("Backrooms." + name))
                    .FirstOrDefault(candidate => candidate != null);
                if (type == null) throw new MissingMemberException("Backrooms." + name);
                types.Add(name, type);
            }
            return type;
        }

        private static MemberInfo Member(Type type, string name)
        {
            Dictionary<string, MemberInfo> map;
            if (!members.TryGetValue(type, out map)) members.Add(type, map = new Dictionary<string, MemberInfo>());
            MemberInfo member;
            if (!map.TryGetValue(name, out member))
            {
                member = (MemberInfo)type.GetField(name, Flags) ?? type.GetProperty(name, Flags);
                map.Add(name, member);
            }
            return member;
        }

        internal static object Read(object target, string name)
        {
            if (target == null) return null;
            var type = target as Type;
            var member = Member(type ?? target.GetType(), name);
            if (type != null) target = null;
            var field = member as FieldInfo;
            if (field != null) return field.GetValue(target);
            var property = member as PropertyInfo;
            return property == null ? null : property.GetValue(target, null);
        }

        internal static void Write(object target, string name, object value)
        {
            var member = Member(target.GetType(), name);
            var field = member as FieldInfo;
            if (field != null) field.SetValue(target, value);
            else if (member is PropertyInfo) ((PropertyInfo)member).SetValue(target, value, null);
            else throw new MissingMemberException(target.GetType().FullName, name);
        }

        internal static MethodInfo Method(Type type, string name, params Type[] parameters)
        {
            var method = type.GetMethod(name, Flags, null, parameters, null);
            if (method == null) throw new MissingMethodException(type.FullName, name);
            return method;
        }

        internal static IEnumerable<object> Each(object value)
        {
            var list = value as IEnumerable;
            return list == null ? Enumerable.Empty<object>() : list.Cast<object>().Where(row => row != null);
        }

        internal static string Text(object target, string name) { return Convert.ToString(Read(target, name)); }
        internal static string Id(object value) { return Text(value, "id"); }
        internal static int Number(object target, string name) { return Convert.ToInt32(Read(target, name)); }
        internal static bool Yes(object target, string name) { return Equals(Read(target, name), true); }

        internal static bool Guest(object game)
        {
            return Yes(game, "Guest") && !Yes(game, "SteamRoom") &&
                string.IsNullOrEmpty(Text(game, "RoomCode"));
        }

        internal static object OwnPlayer(object game, object server)
        {
            return Yes(server, "SoloNow") ? LocalHostPlayer(game, server) : null;
        }

        internal static object LocalHostPlayer(object game, object server)
        {
            if (!Guest(game) || server == null || !ReferenceEquals(Read(game, "server"), server)) return null;
            var players = Read(server, "players") as IList;
            if (players == null || players.Count != 1) return null;
            var net = Read(game, "net");
            var localId = Read(net, "LocalClientId");
            if (!Yes(net, "IsHost") || localId == null || !Equals(Read(players[0], "id"), localId)) return null;
            var peers = Each(Read(net, "ConnectedClientsIds")).ToArray();
            return peers.Length == 1 && Equals(peers[0], localId) ? players[0] : null;
        }
    }

    internal sealed class Choice
    {
        internal readonly object Value;
        internal readonly string Id;
        internal readonly string Name;
        internal string SearchExtra = "";
        internal string Label { get { return Name == Id ? Id : Name + "  [" + Id + "]"; } }
        internal Choice(object value, string nameField)
        {
            Value = value;
            Id = Game.Id(value);
            Name = Game.Text(value, nameField);
            if (string.IsNullOrEmpty(Name)) Name = Id;
        }
    }

    internal sealed class Catalog
    {
        internal readonly Choice[] Items, Skills, Floors, Affixes, Events, Characters, Conditions, Quests, RoleEvents;

        internal Catalog(string role = "")
        {
            var content = Game.TypeOf("GameContent");
            Items = Choices(Game.Each(Game.Read(Game.TypeOf("Items"), "All")), "name");
            Floors = Choices(Game.Each(Game.Read(content, "Levels")), "title");
            Affixes = Choices(Game.Each(Game.Read(Game.TypeOf("WeaponAffixes"), "All")), "name");
            Characters = Choices(Game.Each(Game.Read(content, "Characters")), "name");
            Conditions = Choices(Game.Each(Game.Read(content, "Traits")).Where(trait => Game.Yes(trait, "condition")), "name");
            Skills = Choices(Game.Each(Game.Read(content, "Skills")).Concat(
                Game.Each(Game.Method(Game.TypeOf("SecondItems"), "Skills").Invoke(null, null))), "name");
            Quests = Choices(Game.Each(Game.Read(content, "Quests")), "title");
            foreach (var quest in Quests)
                quest.SearchExtra = Game.Text(quest.Value, "giver") + " " + Game.Text(quest.Value, "giverLevel") + " " +
                    Game.Text(quest.Value, "goal") + " " + string.Join(" ", Game.Each(Game.Read(quest.Value, "stepGoals")).OfType<string>().ToArray());
            var floorEvents = Floors.SelectMany(floor =>
                new[] { "events", "restEvents", "transitions", "shifts", "scatterEvents" }
                    .SelectMany(field => Game.Each(Game.Read(floor.Value, field))));
            var packs = Game.TypeOf("ContentPacks");
            var rolePack = Game.Read(packs, "packs") as IDictionary;
            var packaged = rolePack == null || string.IsNullOrEmpty(role) || !rolePack.Contains(role)
                ? Enumerable.Empty<object>() : Game.Each(Game.Read(rolePack[role], "events"));
            var roleOwned = new HashSet<object>(packaged);
            var roleChoice = Characters.FirstOrDefault(character => character.Id == role);
            if (roleChoice != null)
                roleOwned.UnionWith(Quests.Where(quest => Game.Text(quest.Value, "giver") == roleChoice.Name)
                    .Select(quest => Game.Read(quest.Value, "turnIn")).Where(row => row != null));
            Events = Choices(roleOwned.Concat(floorEvents).Concat(
                new[] { "CommonEvents", "CharacterEvents", "CodeCharacterEvents", "FallenEvents" }
                    .SelectMany(field => Game.Each(Game.Read(content, field))))
                .Concat(Game.Each(Game.Method(packs, "LoadedEvents").Invoke(null, null)))
                .Concat(Quests.Select(quest => Game.Read(quest.Value, "turnIn")).Where(row => row != null)), "title");
            RoleEvents = IndexRoleEvents(role, roleOwned, roleChoice);
        }

        private Choice[] IndexRoleEvents(string role, HashSet<object> roleOwned, Choice character)
        {
            if (string.IsNullOrEmpty(role)) return new Choice[0];
            var seconds = new HashSet<string>(Game.Each(Game.Method(Game.TypeOf("SecondItems"), "Ids").Invoke(null, null)).OfType<string>());
            var personal = Items.Where(item => Game.Yes(item.Value, "personal") || seconds.Contains(item.Id))
                .ToDictionary(item => item.Id);
            var result = new List<Choice>();
            foreach (var row in Events)
            {
                bool related = roleOwned.Contains(row.Value) || MatchesRole(row.Value, role);
                var ownedRewards = new HashSet<string>();
                ReadRoleLinks(row.Value, role, personal, new HashSet<object>(), ownedRewards, ref related, 0);
                if (!related) continue;
                row.SearchExtra = (character == null ? role : character.Label) + " " + Game.Text(row.Value, "path") + " " +
                    string.Join(" ", Game.Each(Game.Read(row.Value, "levels")).OfType<string>().ToArray()) + " " +
                    string.Join(" ", ownedRewards.Select(id => personal[id].Label).ToArray());
                result.Add(row);
            }
            return result.ToArray();
        }

        private static readonly string[] RoleFields = { "character", "with" };
        private static readonly string[] RewardFields = { "items", "randomItem", "loot" };
        private static readonly string[] EventFields =
            { "options", "branches", "requirement", "success", "failure", "successAlt", "failureAlt", "outcome", "next", "stages" };

        private static bool MatchesRole(object value, string role)
        {
            return RoleFields.Any(field => Game.Text(value, field).Split(new[] { ',', '|', '&', ' ' },
                StringSplitOptions.RemoveEmptyEntries).Contains(role));
        }

        private static void ReadRoleLinks(object node, string role, Dictionary<string, Choice> personal,
            HashSet<object> seen, HashSet<string> items, ref bool related, int depth)
        {
            if (node == null || depth > 10 || !seen.Add(node)) return;
            if (MatchesRole(node, role)) related = true;
            foreach (string field in RewardFields)
                foreach (string raw in Game.Each(Game.Read(node, field)).OfType<string>())
                {
                    string id = raw.Split('*')[0].Trim();
                    Choice reward;
                    if (!personal.TryGetValue(id, out reward)) continue;
                    items.Add(id);
                    if (Game.Each(Game.Read(reward.Value, "worksFor")).OfType<string>().Contains(role)) related = true;
                }
            foreach (string field in EventFields)
            {
                var child = Game.Read(node, field);
                if (child is IEnumerable && !(child is string))
                    foreach (var row in Game.Each(child)) ReadRoleLinks(row, role, personal, seen, items, ref related, depth + 1);
                else if (child != null && child.GetType().Namespace == "Backrooms")
                    ReadRoleLinks(child, role, personal, seen, items, ref related, depth + 1);
            }
        }

        private static Choice[] Choices(IEnumerable<object> values, string nameField)
        {
            return values.Select(value => new Choice(value, nameField))
                .Where(row => !string.IsNullOrEmpty(row.Id))
                .GroupBy(row => row.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
                .OrderBy(row => row.Name, StringComparer.CurrentCulture).ToArray();
        }
    }
}
