using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    public sealed partial class Extraction
    {
        private object Native(Cargo piece)
        {
            return live.FirstOrDefault(pair => ReferenceEquals(pair.Value, piece)).Key;
        }

        private void RebindAfterSaveFailure()
        {
            foreach (var pair in live.ToArray())
            {
                var replacement = inv.Find(pair.Value.key);
                if (replacement == null) live.Remove(pair.Key);
                else live[pair.Key] = replacement;
            }
        }

        private Cargo Project(object instance)
        {
            Cargo piece;
            string id = Game.Id(instance);
            if (live.TryGetValue(instance, out piece))
            {
                if (piece.item == id)
                {
                    StoreDefinition(piece);
                    return piece;
                }
                Retire(piece, true);
                live.Remove(instance);
            }
            if (!inv.Catalog.ContainsKey(id))
            {
                var definition = itemGet.Invoke(null, new object[] { id });
                if (Game.Id(definition) != id) return null;
                inv.Catalog.Add(id, ExtractionCatalog.ConvertItem(definition));
            }
            piece = inv.Create(id);
            StoreDefinition(piece);
            S.items.Add(piece);
            live.Add(instance, piece);
            return piece;
        }

        private void Retire(Cargo piece, bool rescueContents)
        {
            foreach (var child in inv.Inside(piece.key).ToArray())
            {
                child.parent = null;
                if (rescueContents) continue;
                // At settlement the contents are already in the native inventory.
                // Repack them before removing a temporary or role-issued container.
                if (inv.Fit(child, "safe")) continue;
                var bag = inv.WornBag();
                if (bag != null && bag != piece && inv.Fit(child, bag.key)) continue;
                if (inv.Fit(child, "ground")) continue;
                inv.Remove(child);
            }
            S.items.Remove(piece);
        }

        private void CarryOrGround(Cargo piece)
        {
            var bag = inv.WornBag();
            if (bag != null && bag != piece && TryInside(piece, bag)) return;
            if (inv.Fit(piece, "safe")) return;
            if (!inv.Fit(piece, "ground")) Inventory.Place(piece, "ground", 0, 50, false);
        }

        private bool TryInside(Cargo piece, Cargo bag)
        {
            if (inv.Fit(piece, bag.key)) return true;
            return inv.Inside(bag.key).Where(child => child != piece && inv.Definition(child).Bag)
                .ToArray().Any(child => TryInside(piece, child));
        }

        private void Reconcile()
        {
            var bag = Bag;
            var ground = Ground;
            var gear = Gear;
            if (bag == null || ground == null || gear == null) return;
            var refs = new HashSet<object>(Game.Each(bag).Concat(Game.Each(ground)).Concat(Game.Each(gear)).Where(IsItem));
            foreach (var pair in live.Where(pair => !refs.Contains(pair.Key)).ToArray())
            {
                Retire(pair.Value, true);
                live.Remove(pair.Key);
            }

            var worn = new HashSet<object>();
            for (int i = 0; i < Math.Min(gear.Length, NativeSlots.Length); i++)
            {
                var instance = gear.GetValue(i);
                if (!IsItem(instance) || !worn.Add(instance)) continue;
                var piece = Project(instance);
                if (piece == null) continue;
                string slot = "@" + NativeSlots[i];
                foreach (var previous in inv.Inside(slot).Where(row => row != piece).ToArray()) previous.parent = null;
                Inventory.Place(piece, slot, 0, 0, false);
            }

            foreach (var instance in Game.Each(ground).Where(IsItem).ToArray())
            {
                var piece = Project(instance);
                if (piece == null || inv.Root(piece) == "ground") continue;
                if (inv.Find(piece.parent) != null) continue;
                if (!inv.Fit(piece, "ground")) Inventory.Place(piece, "ground", 0, 50, false);
            }

            foreach (var instance in Game.Each(bag).Where(IsItem).ToArray())
            {
                var piece = Project(instance);
                if (piece == null || worn.Contains(instance)) continue;
                string root = inv.Root(piece);
                if (root == "safe" || root == "@Backpack" && piece.parent != "@Backpack") continue;
                if (root != "ground" || piece.parent == "ground") CarryOrGround(piece);
                if (inv.Root(piece) == "ground")
                {
                    bag.Remove(instance);
                    if (!ground.Contains(instance)) ground.Add(instance);
                }
            }

            foreach (var instance in Game.Each(ground).Where(IsItem).ToArray())
            {
                Cargo piece;
                if (!live.TryGetValue(instance, out piece) || piece.parent == "ground") continue;
                if (inv.Root(piece) == "@Backpack")
                {
                    ground.Remove(instance);
                    if (!bag.Contains(instance)) bag.Add(instance);
                }
            }
        }

        private void NativeAction(string action, int index, int hand = 0)
        {
            handleItem.Invoke(server, new[] { Game.Read(actor, "id"), Enum.Parse(itemAction, action), (object)index, hand });
        }

        private string CheckMove(Cargo piece, string target, int x, int y, bool rotated)
        {
            if (!CanMove) return "請在探索、商店或戰鬥結果畫面整理裝備。";
            if (piece != null && !inv.Accessible(piece)) return "現在無法取用這件物品。";
            string blocked = inv.CanPlace(piece, target, x, y, rotated);
            if (blocked != null) return blocked;
            if (target == "@primary" || target == "@secondary")
            {
                string opposite = target == "@primary" ? "@secondary" : "@primary";
                var other = inv.Inside(opposite).FirstOrDefault();
                if (other != null && other != piece && (IsTwoHanded(piece) || IsTwoHanded(other))) return "雙手武器需要空出另一手。";
            }
            return null;
        }

        private bool IsTwoHanded(Cargo piece)
        {
            var def = itemGet.Invoke(null, new object[] { piece.item });
            string hand = Game.Text(def, "handedness");
            return hand == "Two" || hand == "TwoHanded";
        }

        private void Move(Cargo piece, string target, int x, int y, bool turned)
        {
            string blocked = CheckMove(piece, target, x, y, turned);
            if (blocked != null) throw new InvalidOperationException(blocked);
            if (!Raid)
            {
                Persist(() =>
                {
                    var formerBag = inv.Find(piece.parent);
                    Inventory.Place(piece, target, x, y, turned);
                    if (formerBag != null && !inv.Inside(formerBag.key).Any()) formerBag.legacyLayout = false;
                });
                return;
            }

            object instance = Native(piece);
            if (instance == null) return;
            var oldSlot = Array.IndexOf(NativeSlots, piece.parent.StartsWith("@", StringComparison.Ordinal) ?
                piece.parent.Substring(1) : "");
            int slot = target.StartsWith("@", StringComparison.Ordinal) ? Array.IndexOf(NativeSlots, target.Substring(1)) : -1;
            string source = inv.Root(piece);
            string destination = inv.Root(inv.Find(target) ?? piece);
            bool toGround = target == "ground" || inv.Find(target) != null && destination == "ground";
            if (oldSlot >= 0 && oldSlot != slot)
            {
                NativeAction("Unequip", oldSlot);
                if (!Bag.Contains(instance)) throw new InvalidOperationException("這件裝備目前無法卸下。");
            }
            if (source == "ground" && !toGround)
            {
                NativeAction("Pickup", Ground.IndexOf(instance));
                if (Ground.Contains(instance)) throw new InvalidOperationException("這件物品目前無法拾取。");
                if (!Bag.Contains(instance))
                {
                    Reconcile();
                    CheckpointSafe();
                    publish.Invoke(game, null);
                    return;
                }
            }
            if (source != "ground" && toGround)
            {
                NativeAction("Drop", Bag.IndexOf(instance));
                if (!Ground.Contains(instance)) throw new InvalidOperationException("這件物品目前無法丟下。");
            }
            if (slot >= 0 && oldSlot != slot)
            {
                NativeAction("Equip", Bag.IndexOf(instance), slot == 1 ? 1 : 0);
                bool equipped = Game.Each(Gear).Contains(instance);
                if (!equipped)
                {
                    Reconcile();
                    publish.Invoke(game, null);
                    throw new InvalidOperationException("原版穿戴條件目前不允許裝上這件物品。");
                }
            }
            else Inventory.Place(piece, target, x, y, turned);

            Reconcile();
            CheckpointSafe();
            publish.Invoke(game, null);
        }

        private bool MoveToFirstSpace(Cargo piece, string target)
        {
            int x, y;
            bool rotated;
            if (!inv.FindSpace(piece, target, piece.rotated, out x, out y, out rotated)) return false;
            Move(piece, target, x, y, rotated);
            return true;
        }

        private IEnumerable<Cargo> CarryBags(Cargo bag)
        {
            if (bag == null) yield break;
            yield return bag;
            foreach (var child in inv.Inside(bag.key).Where(row => inv.Definition(row).Bag))
                foreach (var nested in CarryBags(child)) yield return nested;
        }

        private void QuickMove(string key)
        {
            var piece = inv.Find(key);
            if (!CanMove || !inv.Accessible(piece)) throw new InvalidOperationException("現在無法移動這件物品。");
            string root = inv.Root(piece);
            if (!Raid && root != "stash")
            {
                if (MoveToFirstSpace(piece, "stash")) return;
                throw new InvalidOperationException("倉庫沒有足夠格子。");
            }
            var openBags = bagWindows.Select(window => inv.Find(window.Key))
                .Where(bag => inv.Accessible(bag) && (Raid ? inv.Root(bag) == "@Backpack" : inv.Root(bag) != "stash"));
            var targets = openBags.Concat(CarryBags(inv.WornBag())).Select(bag => bag.key).Distinct();
            foreach (string target in targets)
                if (target != piece.parent && MoveToFirstSpace(piece, target)) return;
            if (root != "safe" && MoveToFirstSpace(piece, "safe")) return;
            if (inv.Definition(piece).Bag && inv.WornBag() == null)
            {
                Move(piece, "@Backpack", 0, 0, false);
                return;
            }
            throw new InvalidOperationException("隨身背包和安全箱沒有可用格子。");
        }

        private void Use(Cargo piece)
        {
            if (!Raid || !CanMove || inv.Root(piece) == "ground")
                throw new InvalidOperationException("請先拾取物品，並在可以使用物品的畫面操作。");
            int index = Bag.IndexOf(Native(piece));
            if (index < 0) throw new InvalidOperationException("請先把它放入隨身背包或安全箱。");
            NativeAction("Use", index);
            Reconcile();
            CheckpointSafe();
            publish.Invoke(game, null);
        }
    }
}
