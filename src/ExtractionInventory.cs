using System;
using System.Collections.Generic;
using System.Linq;

namespace BackroomsExtraction
{
    [Serializable]
    internal sealed class Cargo
    {
        public string key, item, parent;
        public int x, y;
        public bool rotated;
        public string payload;
        public string definition;
        public bool legacyLayout;
    }

    [Serializable]
    internal sealed class Profile
    {
        public int version = 2, bank = 50, wallet;
        public string outcome;
        public bool raid;
        public int layoutRevision;
        public List<Cargo> items = new List<Cargo>();
        public List<Cargo> unavailable = new List<Cargo>();
    }

    internal sealed class Item
    {
        internal string Id, Name, Slot, Kind;
        internal int W, H, BagW, BagH, OldBagW, OldBagH, Divider, Price, Damage, Armor, Food, Water, Heal, Calming;
        internal bool Bag { get { return BagW > 0; } }
        internal bool Usable { get { return Food > 0 || Water > 0 || Heal > 0 || Calming > 0; } }
    }

    internal sealed class Inventory
    {
        internal static readonly string[] Slots = { "Head", "Body", "Waist", "Trinket", "Cloak", "Hands", "Feet", "Trinket2", "Backpack", "primary", "secondary", "Trinket3" };
        internal readonly Dictionary<string, Item> Catalog;
        internal Profile State;

        internal Inventory(Dictionary<string, Item> catalog, Profile state) { Catalog = catalog; State = state; }
        internal Cargo Find(string key) { return State.items.FirstOrDefault(i => i.key == key); }
        internal Item Definition(Cargo item) { return Catalog[item.item]; }
        internal IEnumerable<Cargo> Inside(string parent) { return State.items.Where(i => i.parent == parent); }
        internal Cargo WornBag() { return Inside("@Backpack").FirstOrDefault(); }
        internal static int Width(Item item, bool rotated) { return rotated ? item.H : item.W; }
        internal static int Height(Item item, bool rotated) { return rotated ? item.W : item.H; }

        internal bool Size(string parent, out int width, out int height)
        {
            width = height = 0;
            switch (parent)
            {
                case "stash": width = 10; height = 50; return !State.raid;
                case "safe": width = height = 2; return true;
                case "ground": width = 10; height = 50; return State.raid;
            }
            var holder = Find(parent);
            if (holder == null) return false;
            var item = Definition(holder);
            if (!item.Bag || (State.raid && Root(holder) == "stash")) return false;
            width = holder.legacyLayout ? item.OldBagW : item.BagW;
            height = holder.legacyLayout ? item.OldBagH : item.BagH;
            return true;
        }

        internal int Divider(string parent)
        {
            var holder = Find(parent);
            return holder == null || holder.legacyLayout ? 0 : Definition(holder).Divider;
        }

        internal string BagSize(Cargo bag)
        {
            int w, h;
            if (!Size(bag.key, out w, out h)) return "";
            int split = Divider(bag.key);
            return split == 0 ? w + "×" + h : w + "×" + split + " ＋ " + w + "×" + (h - split);
        }

        internal string Root(Cargo item)
        {
            string parent = item.parent;
            for (int i = 0; i < 4; i++)
            {
                var holder = Find(parent);
                if (holder == null) return parent;
                parent = holder.parent;
            }
            return "";
        }

        internal bool Accessible(Cargo item)
        {
            if (item == null) return false;
            string root = Root(item);
            return root == "safe" || (root != null && root.StartsWith("@", StringComparison.Ordinal)) ||
                (State.raid ? root == "ground" : root == "stash");
        }

        private int BagHeight(Cargo item)
        {
            if (!Definition(item).Bag) return 0;
            return 1 + Inside(item.key).Select(BagHeight).DefaultIfEmpty(0).Max();
        }

        internal string CanPlace(Cargo piece, string parent, int x, int y, bool rotated)
        {
            if (piece == null || string.IsNullOrEmpty(parent)) return "請拖到可用的格子。";
            var item = Definition(piece);

            if (parent.StartsWith("@", StringComparison.Ordinal))
            {
                string slot = parent.Substring(1);
                string type = slot == "primary" || slot == "secondary" ? "Weapon" : slot.StartsWith("Trinket", StringComparison.Ordinal) ? "Trinket" : slot;
                if (!Slots.Contains(slot) || item.Slot != type) return "物品與裝備欄位不相容。";
                return Inside(parent).Any(other => other != piece) ? "裝備欄位已有物品。" : null;
            }

            int w, h;
            if (!Size(parent, out w, out h)) return "這個容器目前無法存取。";
            if (parent == "safe" && item.Bag) return "安全箱不能放背包。";
            int parents = 0;
            for (var holder = Find(parent); holder != null; holder = Find(holder.parent))
            {
                if (holder == piece || ++parents > 3) return "無法把背包放進自己或自己的內層。";
            }
            if (parents + BagHeight(piece) > 3) return "背包最多三層（包含最外層）。";
            int pw = Width(item, rotated), ph = Height(item, rotated);
            if (x < 0 || y < 0 || x + pw > w || y + ph > h) return "超出格子邊界。";
            int divider = Divider(parent);
            if (y < divider && y + ph > divider) return "物品不能跨過背包隔板。";
            foreach (var other in Inside(parent))
            {
                if (other == piece) continue;
                var od = Definition(other);
                if (x < other.x + Width(od, other.rotated) && x + pw > other.x &&
                    y < other.y + Height(od, other.rotated) && y + ph > other.y)
                    return "這些格子已被占用。";
            }
            return null;
        }

        internal bool Fit(Cargo piece, string parent)
        {
            int x, y;
            bool turned;
            if (!FindSpace(piece, parent, piece.rotated, out x, out y, out turned)) return false;
            Place(piece, parent, x, y, turned);
            return true;
        }

        internal bool FindSpace(Cargo piece, string parent, bool preferRotated, out int x, out int y, out bool rotated)
        {
            int width, height;
            x = y = 0;
            rotated = preferRotated;
            if (!Size(parent, out width, out height)) return false;
            for (y = 0; y < height; y++)
                for (x = 0; x < width; x++)
                {
                    if (CanPlace(piece, parent, x, y, preferRotated) == null) return true;
                    if (CanPlace(piece, parent, x, y, !preferRotated) == null)
                    {
                        rotated = !preferRotated;
                        return true;
                    }
                }
            return false;
        }

        internal static void Place(Cargo piece, string parent, int x, int y, bool rotated)
        {
            piece.parent = parent; piece.x = x; piece.y = y; piece.rotated = rotated;
        }

        internal Cargo Create(string item)
        {
            return new Cargo { key = Guid.NewGuid().ToString("N"), item = item };
        }

        internal void Remove(Cargo piece)
        {
            foreach (var child in Inside(piece.key).ToArray()) Remove(child);
            State.items.Remove(piece);
        }

        internal void RemoveRoot(string root)
        {
            foreach (var piece in Inside(root).ToArray()) Remove(piece);
        }

        internal void Settle(bool alive)
        {
            RemoveRoot("ground");
            if (alive) State.bank += State.wallet;
            else foreach (string slot in Slots) RemoveRoot("@" + slot);
            State.raid = false;
            State.wallet = 0;
        }
    }
}
