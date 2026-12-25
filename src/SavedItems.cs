using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    public sealed partial class Extraction
    {
        private readonly Dictionary<string, object> restoredDefinitions = new Dictionary<string, object>();

        private static bool CustomId(string id)
        {
            Guid key;
            return id != null && id.StartsWith("workshop_", StringComparison.Ordinal) &&
                Guid.TryParseExact(id.Substring("workshop_".Length), "N", out key);
        }

        private bool ResolveSavedDefinitions(Profile state, Dictionary<string, Item> catalog)
        {
            var missing = new HashSet<string>();
            foreach (var group in state.items.GroupBy(piece => piece.item))
            {
                string id = group.Key;
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("倉庫內有缺少物品 ID 的紀錄。");
                if (catalog.ContainsKey(id)) continue;
                var definition = itemGet.Invoke(null, new object[] { id });
                if (Game.Id(definition) != id && CustomId(id))
                {
                    var raw = group.Select(piece => piece.definition).FirstOrDefault(value => !string.IsNullOrEmpty(value));
                    definition = RestoreDefinition(id, raw);
                }
                if (Game.Id(definition) == id) catalog.Add(id, ExtractionCatalog.ConvertItem(definition));
                else missing.UnionWith(group.Select(piece => piece.key));
            }
            if (missing.Count == 0) return false;
            // Preserve the contents of an unavailable container together with its original coordinates and saves.
            var children = state.items.ToLookup(piece => piece.parent);
            var roots = new Queue<string>(missing);
            while (roots.Count != 0)
                foreach (var child in children[roots.Dequeue()])
                    if (missing.Add(child.key)) roots.Enqueue(child.key);
            foreach (var piece in state.items.Where(piece => missing.Contains(piece.key)))
                if (!state.unavailable.Any(row => row.key == piece.key)) state.unavailable.Add(piece);
            state.items.RemoveAll(piece => missing.Contains(piece.key));
            Logger.LogWarning("Preserved " + missing.Count + " cargo entries without item definitions.");
            return true;
        }

        private object RestoreDefinition(string id, string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var definition = JsonConvert.DeserializeObject(json, Game.TypeOf("ItemDef"));
                if (Game.Id(definition) != id || string.IsNullOrWhiteSpace(Game.Text(definition, "name"))) return null;
                var registry = Game.Read(Game.TypeOf("Items"), "byId") as IDictionary;
                if (registry == null) return null;
                if (registry.Contains(id)) return registry[id];
                registry.Add(id, definition);
                restoredDefinitions.Add(id, definition);
                return definition;
            }
            catch (Exception error)
            {
                Logger.LogWarning("Unable to restore a custom item definition: " + error.GetBaseException().Message);
                return null;
            }
        }

        private void StoreDefinition(Cargo piece)
        {
            if (!CustomId(piece.item) || !string.IsNullOrEmpty(piece.definition)) return;
            var definition = itemGet.Invoke(null, new object[] { piece.item });
            if (Game.Id(definition) == piece.item) piece.definition = JsonConvert.SerializeObject(definition);
        }

        private void ReleaseSavedDefinitions()
        {
            if (restoredDefinitions.Count == 0) return;
            var registry = Game.Read(Game.TypeOf("Items"), "byId") as IDictionary;
            if (registry != null)
                foreach (var pair in restoredDefinitions)
                    if (ReferenceEquals(registry[pair.Key], pair.Value)) registry.Remove(pair.Key);
            restoredDefinitions.Clear();
        }
    }
}
