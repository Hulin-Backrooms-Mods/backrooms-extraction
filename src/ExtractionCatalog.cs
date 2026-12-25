using System;
using System.Collections.Generic;
using System.Linq;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    internal static class ExtractionCatalog
    {
        internal static Dictionary<string, Item> Read()
        {
            return Game.Each(Game.Read(Game.TypeOf("Items"), "All")).Where(row => !string.IsNullOrEmpty(Game.Id(row)))
                .GroupBy(Game.Id).Select(group => ConvertItem(group.First())).ToDictionary(item => item.Id);
        }

        internal static Item ConvertItem(object definition)
        {
            string slot = Game.Text(definition, "slot");
            string name = Game.Text(definition, "name");
            var item = new Item
            {
                Id=Game.Id(definition), Name=name, Slot=slot, Kind="物資", W=1, H=1,
                Price=Math.Max(2, Math.Min(90, Game.Number(definition, "price"))),
                Damage=Math.Max(2, Math.Min(20, Game.Number(definition, "damage"))),
                Armor=Math.Max(0, Math.Min(6, Game.Number(definition, "armor"))),
                Food=Math.Max(0, Game.Number(definition, "food")),
                Water=Math.Max(0, Game.Number(definition, "water")),
                Heal=Math.Max(0, Math.Max(Game.Number(definition, "heal"), Game.Number(definition, "healDice"))),
                Calming=Math.Max(0, Game.Number(definition, "calm"))
            };
            switch (slot)
            {
                case "Backpack":
                    int bonus = Math.Max(0, Game.Number(definition, "capacity"));
                    item.OldBagW = bonus >= 10 ? 5 : bonus >= 4 ? 4 : 3;
                    item.OldBagH = Math.Max(3, Math.Min(10, 3 + bonus / 4));
                    item.BagW = bonus >= 10 ? 5 : bonus >= 4 ? 4 : 3;
                    item.BagH = bonus >= 10 ? 5 : bonus >= 6 ? 4 : bonus >= 4 ? 3 : bonus >= 2 ? 4 : 3;
                    switch (item.Id)
                    {
                        case "tattered_pouch": item.BagW = 3; item.BagH = 3; break;
                        case "sling_bag":
                        case "sk_sidebag": item.BagW = 3; item.BagH = 4; break;
                        case "hide_pack": item.BagW = 4; item.BagH = 4; break;
                        case "bottomless_bag": item.BagW = 4; item.BagH = 5; break;
                        case "hiking_pack":
                        case "frame_pack":
                        case "military_pack": item.BagW = 5; item.BagH = 5; break;
                        case "school_bag":
                        case "bn_bag": item.BagW = 4; item.BagH = 3; item.Divider = 2; break;
                        case "wanderer_rucksack":
                        case "meg_field_pack": item.BagW = 4; item.BagH = 4; item.Divider = 2; break;
                    }
                    item.W = bonus >= 10 ? 3 : 2;
                    item.H = bonus >= 6 ? 3 : 2;
                    item.Kind = "背包";
                    break;
                case "Weapon":
                    item.W = Game.Text(definition, "handedness").IndexOf("Two", StringComparison.OrdinalIgnoreCase) >= 0 ? 4 : 2;
                    string weapon = Game.Text(definition, "weaponType");
                    item.H = weapon == "Ranged" ? 2 : 1;
                    item.Kind = "武器";
                    break;
                case "Body": item.W = 2; item.H = 3; item.Kind = "胸甲"; break;
                case "Cloak": item.W = 2; item.H = 2; item.Kind = "斗篷"; break;
                case "Head": item.W = 2; item.H = 2; item.Kind = "頭部"; break;
                case "Feet": item.W = 2; item.H = 2; item.Kind = "足部"; break;
                case "Hands": item.W = 2; item.Kind = "手部"; break;
                case "Waist": item.W = 2; item.Kind = "腰部"; break;
                case "Trinket": item.Kind = "飾品"; break;
                case "Ammo": item.Kind = "彈藥"; break;
                case "Consumable":
                    if (item.Water > 0 && name.IndexOf("罐頭", StringComparison.Ordinal) < 0) { item.W = 2; item.Kind = "飲品"; }
                    else if (item.Food > 0 || name.Contains("罐頭")) item.Kind = "食物";
                    else if (item.Heal > 0 || item.Calming > 0) item.Kind = "醫療";
                    else item.Kind = "消耗品";
                    break;
            }
            return item;
        }
    }
}
