using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    [BepInPlugin("local.hulin.extraction", "Backrooms Extraction", "0.3.1")]
    public sealed partial class Extraction : BaseUnityPlugin
    {
        private const int MaxCoins = 99999999;
        private const string ExitFlag = "extraction_field_departure";
        private static Extraction active;
        private static readonly string[] NativeSlots =
            { "primary", "secondary", "Head", "Body", "Feet", "Trinket", "Trinket2", "Backpack", "Hands", "Cloak", "Waist", "Trinket3" };
        private readonly Dictionary<object, Cargo> live = new Dictionary<object, Cargo>();
        private readonly HashSet<object> issued = new HashSet<object>();
        private readonly HashSet<string> offered = new HashSet<string>();
        private readonly System.Random random = new System.Random();
        private UnityEngine.Object game;
        private object server, actor;
        private Harmony harmony;
        private GameObject shield;
        private RectTransform shieldRect;
        private Font font;
        private Inventory inv;
        private Item[] vendorItems;
        private bool reopenLobby;
        private bool usable, armed, open, vendor, loading, advancedBag, departure, leaving;
        private int openedFrame;
        private float retryAt;
        private float nextSafeCheckpoint;
        private Profile raidCheckpoint;
        private string safeSignature;
        private object lastResultServer;
        private string savePath, notice, funds = "0";
        private Action pending;
        private MethodInfo itemGet, handleItem, beginEvent, endGame, publish, syncStats, freshUses;
        private Type instanceType, itemAction;
        private Profile S { get { return inv.State; } }
        private IList Bag { get { return (IList)Game.Read(actor, "inventory"); } }
        private IList Ground { get { return (IList)Game.Read(server, "ground"); } }
        private Array Gear { get { return (Array)Game.Read(actor, "equipment"); } }
        private bool Raid { get { return inv != null && S.raid && actor != null; } }
        private bool CanMove { get { return !Raid || Game.Yes(actor, "Alive") && Game.Yes(server, "CanManageItems"); } }
        private object Host { get { return Game.Read(game, "server"); } }

        private void Awake()
        {
            savePath = Path.Combine(Paths.ConfigPath, "BackroomsExtraction", "adventure-profile.json");
            harmony = new Harmony("local.hulin.extraction");
            try
            {
                var s = Game.TypeOf("GameServer");
                var p = Game.TypeOf("GameServer+Player");
                var ui = Game.TypeOf("GameUI");
                instanceType = Game.TypeOf("ItemInstance");
                itemAction = Game.TypeOf("ItemAction");
                var eventType = Game.TypeOf("EventDef");
                itemGet = Game.Method(Game.TypeOf("Items"), "Get", typeof(string));
                handleItem = Game.Method(s, "HandleItem", typeof(ulong), itemAction, typeof(int), typeof(int));
                beginEvent = Game.Method(s, "StartEvent", eventType, typeof(bool));
                endGame = Game.Method(s, "EndGame", typeof(bool), typeof(string));
                publish = Game.Method(Game.TypeOf("BackroomsGame"), "BroadcastState");
                syncStats = Game.Method(s, "SyncMaxStats", p);
                freshUses = Game.Method(s, "FreshUses", Game.TypeOf("ItemDef"));
                Patch(Game.Method(s, "StartGame"), "Starting", null);
                Patch(Game.Method(s, "EnterLevel", typeof(string)), "InitialGear", null);
                Patch(Game.Method(s, "BeginExplore"), null, "Explore");
                Patch(Game.Method(s, "ApplyOutcome", Game.TypeOf("Outcome"), p, typeof(List<>).MakeGenericType(p)), null, "Outcome");
                Patch(endGame, null, "Ended");
                Patch(Game.Method(p, "get_inventorySize"), null, "GridCapacity");
                Patch(Game.Method(ui, "OpenBag"), "OpenNativeBag", null);
                Patch(Game.Method(ui, "CloseBag"), null, "NativeBagClosed");
                active = this;
                usable = true;
                Logger.LogInfo("Native-adventure extraction ready in the isolated solo lobby.");
            }
            catch (Exception error)
            {
                harmony.UnpatchSelf();
                Logger.LogError(error);
            }
        }

        private void Patch(MethodInfo target, string prefix, string postfix)
        {
            harmony.Patch(target, prefix == null ? null : Hook(prefix), postfix == null ? null : Hook(postfix));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(Extraction).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
        }

        private object LobbyPlayer()
        {
            var host = Host;
            return Game.Text(host, "phase") == "Lobby" ? Game.LocalHostPlayer(game, host) : null;
        }

        private bool OwnRun(object host)
        {
            return Raid && ReferenceEquals(server, host) && ReferenceEquals(Game.LocalHostPlayer(game, host), actor);
        }

        private void Update()
        {
            if (!usable) return;
            if (game == null) game = FindFirstObjectByType(Game.TypeOf("BackroomsGame"));
            if (Raid)
            {
                if (!OwnRun(Host) || Game.Text(server, "phase") == "Lobby") { if (Time.unscaledTime >= retryAt) TrySettle(false); }
                else if (Game.Text(server, "phase") != "GameOver")
                {
                    if (departure && Game.Yes(actor, "Alive") && Game.Text(server, "phase") != "Combat")
                    {
                        leaving = true;
                        departure = false;
                        endGame.Invoke(server, new object[] { true, "" });
                        publish.Invoke(game, null);
                    }
                    else if (!loading)
                    {
                        Reconcile();
                        if (Game.Yes(actor, "Alive") && Time.unscaledTime >= nextSafeCheckpoint)
                        {
                            nextSafeCheckpoint = Time.unscaledTime + .3f;
                            CheckpointSafe();
                        }
                    }
                }
            }
            else if (armed && LobbyPlayer() == null)
            {
                SetOpen(false);
                armed = false;
            }
            if (reopenLobby && LobbyPlayer() != null)
            {
                reopenLobby = false;
                OpenMode();
            }
            if (open && Raid)
            {
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && Time.frameCount != openedFrame)
                    SetOpen(false);
            }
            if (open) UpdateShield();
            Action action = pending;
            pending = null;
            if (action == null) return;
            try { action(); }
            catch (Exception error)
            {
                var cause = error.GetBaseException();
                notice = cause is InvalidOperationException ? cause.Message : "搜打撤操作失敗，詳情已記入日誌。";
                if (!(cause is InvalidOperationException)) Logger.LogError(error);
            }
        }

        private void OpenMode()
        {
            if (LobbyPlayer() == null) return;
            if (inv == null)
            {
                var catalog = ExtractionCatalog.Read();
                var state = File.Exists(savePath) ? JsonConvert.DeserializeObject<Profile>(File.ReadAllText(savePath)) : new Profile();
                if (state == null || state.version != 2 || state.items == null || state.bank < 0)
                    throw new InvalidOperationException("無法讀取搜打撤存檔。原檔已保留。");
                if (state.items.Any(i => string.IsNullOrEmpty(i.key) || string.IsNullOrEmpty(i.parent)) ||
                    state.items.Select(i => i.key).Distinct().Count() != state.items.Count)
                    throw new InvalidOperationException("倉庫的物品資料不完整。原檔已保留。");
                if (state.unavailable == null) state.unavailable = new List<Cargo>();
                bool recovered = ResolveSavedDefinitions(state, catalog);
                inv = new Inventory(catalog, state);
                try
                {
                    bool needsSave = recovered || state.raid || state.layoutRevision == 0 || !File.Exists(savePath);
                    if (state.raid)
                    {
                        inv.Settle(false);
                        S.outcome = "上次戰局中斷，倉庫與安全箱已保留。";
                    }
                    if (S.layoutRevision == 0) UpgradeBagLayouts();
                    if (S.items.Any(i => inv.CanPlace(i, i.parent, i.x, i.y, i.rotated) != null))
                        throw new InvalidOperationException("倉庫的格子配置無法載入。");
                    if (needsSave) Save();
                }
                catch { inv = null; throw; }
                vendorItems = VendorStock(catalog.Values);
                Logger.LogInfo("Extraction catalog loaded: " + catalog.Count + " native items.");
            }
            armed = true;
            notice = S.unavailable.Count == 0 ? S.outcome :
                "有 " + S.unavailable.Count + " 件物品缺少定義，原始紀錄保留在「待辨識」。";
            SetOpen(true);
        }

        private void Save() { Save(S); }

        private void Save(Profile state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savePath));
            string staged = savePath + ".tmp";
            File.WriteAllText(staged, JsonConvert.SerializeObject(state, Formatting.Indented));
            if (File.Exists(savePath)) File.Replace(staged, savePath, savePath + ".bak");
            else File.Move(staged, savePath);
        }

        private void UpgradeBagLayouts()
        {
            foreach (var bag in S.items.Where(piece => inv.Definition(piece).Bag).ToArray())
            {
                var children = inv.Inside(bag.key).ToArray();
                if (children.All(child => inv.CanPlace(child, bag.key, child.x, child.y, child.rotated) == null)) continue;
                var old = children.Select(child => new { child.x, child.y, child.rotated }).ToArray();
                foreach (var child in children) child.parent = null;
                if (children.OrderByDescending(child => inv.Definition(child).W * inv.Definition(child).H)
                    .All(child => inv.Fit(child, bag.key))) continue;
                bag.legacyLayout = true;
                for (int i = 0; i < children.Length; i++)
                    Inventory.Place(children[i], bag.key, old[i].x, old[i].y, old[i].rotated);
            }
            S.layoutRevision = 1;
        }

        private void CheckpointSafe()
        {
            if (raidCheckpoint == null) return;
            var safe = inv.Inside("safe").Select(piece => new { piece, item = Native(piece) })
                .Where(row => row.item != null && Bag.Contains(row.item) && !issued.Contains(row.item) && !NonTransferable(row.item))
                .Select(row => new Cargo
                {
                    key = row.piece.key, item = row.piece.item, parent = "safe", x = row.piece.x, y = row.piece.y,
                    rotated = row.piece.rotated, payload = JsonConvert.SerializeObject(row.item),
                    definition = row.piece.definition
                }).ToArray();
            string signature = JsonConvert.SerializeObject(safe);
            if (signature == safeSignature) return;
            try
            {
                raidCheckpoint.items.RemoveAll(piece => piece.parent == "safe" || safe.Any(row => row.key == piece.key));
                raidCheckpoint.items.AddRange(safe);
                Save(raidCheckpoint);
                safeSignature = signature;
            }
            catch (Exception error)
            {
                nextSafeCheckpoint = Time.unscaledTime + 3f;
                notice = "安全箱備份暫時無法儲存。";
                Logger.LogWarning(error);
            }
        }

        private void Persist(Action action)
        {
            string snapshot = JsonConvert.SerializeObject(S);
            try { action(); Save(); }
            catch { inv.State = JsonConvert.DeserializeObject<Profile>(snapshot); throw; }
        }

        private Item[] VendorStock(IEnumerable<Item> catalog)
        {
            var allowed = catalog.Where(i => i.Bag || i.Usable || i.Slot == "Weapon")
                .Where(i =>
                {
                    var def = itemGet.Invoke(null, new object[] { i.Id });
                    return !Game.Yes(def, "personal") && !Game.Yes(def, "locked") && !Game.Yes(def, "conjured");
                }).ToArray();
            var choices = new[]
            {
                allowed.Where(i => i.Bag).OrderBy(i => i.BagW * i.BagH).ThenBy(i => i.Price).FirstOrDefault(),
                allowed.FirstOrDefault(i => i.Id == "stick") ?? allowed.FirstOrDefault(i => i.Name == "長木棍"),
                allowed.FirstOrDefault(i => i.Id == "bandage"),
                allowed.FirstOrDefault(i => i.Name == "罐頭") ?? allowed.FirstOrDefault(i => i.Name.Contains("罐頭")),
                allowed.FirstOrDefault(i => i.Name == "瓶裝水") ?? allowed.FirstOrDefault(i => i.Name == "杏仁水")
            };
            return choices.Where(i => i != null).ToArray();
        }

        private void Buy(Item item)
        {
            if (Raid || S.bank < item.Price) throw new InvalidOperationException("倉庫硬幣不足。");
            var def = itemGet.Invoke(null, new object[] { item.Id });
            var instance = Activator.CreateInstance(instanceType, item.Id, freshUses.Invoke(null, new[] { def }), "");
            var piece = inv.Create(item.Id);
            piece.payload = JsonConvert.SerializeObject(instance);
            if (!inv.Fit(piece, "stash")) throw new InvalidOperationException("倉庫沒有足夠格子。");
            S.items.Add(piece);
            S.bank -= item.Price;
            notice = "已把「" + item.Name + "」放入倉庫。";
        }

        private static void GridCapacity(object __instance, ref int __result)
        {
            var mod = active;
            if (mod == null || mod.loading || !mod.Raid || !ReferenceEquals(mod.actor, __instance)) return;
            // The grid handles overflow after native item acquisition.
            __result = Math.Max(__result, 250);
        }

        private static bool Starting(object __instance)
        {
            var mod = active;
            if (mod == null || !mod.armed || mod.inv == null || mod.Raid) return true;
            var own = Game.LocalHostPlayer(mod.game, __instance);
            if (own == null) return true;
            try
            {
                PluginInfo other;
                bool gauntlet = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.hulin.endlesscombat", out other) &&
                    Game.Yes(other.Instance, "armed");
                if (gauntlet || Game.Yes(__instance, "PgLobby") || Game.Yes(__instance, "TtOn"))
                    throw new InvalidOperationException("請先取消無限戰鬥或原版特殊模式。");
                int cash;
                if (!int.TryParse(mod.funds, out cash) || cash < 0 || cash > mod.S.bank)
                    throw new InvalidOperationException("攜帶金額須介於 0 和倉庫餘額之間。");
                mod.Persist(() =>
                {
                    mod.S.bank -= cash;
                    mod.S.wallet = cash;
                    mod.S.raid = true;
                    mod.S.outcome = "";
                });
                mod.server = __instance;
                mod.actor = own;
                mod.raidCheckpoint = JsonConvert.DeserializeObject<Profile>(JsonConvert.SerializeObject(mod.S));
                mod.safeSignature = null;
                mod.nextSafeCheckpoint = 0;
                mod.loading = true;
                mod.offered.Clear();
                mod.issued.Clear();
                mod.live.Clear();
                mod.departure = mod.leaving = false;
                mod.SetOpen(false);
                return true;
            }
            catch (Exception error)
            {
                mod.notice = error.GetBaseException().Message;
                mod.Logger.LogWarning(error);
                return false;
            }
        }

        private static void InitialGear(object __instance)
        {
            var mod = active;
            if (mod == null || !mod.loading || !mod.OwnRun(__instance)) return;
            mod.loading = false;
            try { mod.ApplyLoadout(); }
            catch (Exception error)
            {
                mod.Logger.LogError(error);
                mod.TrySettle(false);
            }
        }

        private void ApplyLoadout()
        {
            var gear = Gear;
            for (int i = 0; i < gear.Length; i++)
            {
                var instance = gear.GetValue(i);
                if (IsItem(instance) && IsIssued(instance)) issued.Add(instance);
                else gear.SetValue(null, i);
            }
            var bag = Bag;
            foreach (var x in Game.Each(bag).ToArray())
                if (IsIssued(x)) issued.Add(x);
                else bag.Remove(x);

            var packed = S.items.Where(piece => inv.Root(piece) != "stash").OrderBy(piece =>
                piece.parent == "@Backpack" ? 0 : 1).ToArray();
            foreach (var piece in packed)
            {
                var instance = JsonConvert.DeserializeObject(piece.payload, instanceType);
                if (!IsItem(instance) || Game.Id(instance) != piece.item)
                    throw new InvalidOperationException("找不到裝備資料 " + piece.item);
                if (piece.parent.StartsWith("@", StringComparison.Ordinal))
                {
                    int slot = Array.IndexOf(NativeSlots, piece.parent.Substring(1));
                    if (slot < 0 || slot >= gear.Length || IsItem(gear.GetValue(slot)))
                    {
                        CarryOrGround(piece);
                        if (inv.Root(piece) == "ground") Ground.Add(instance);
                        else Bag.Add(instance);
                    }
                    else gear.SetValue(instance, slot);
                }
                else bag.Add(instance);
                live.Add(instance, piece);
            }
            Game.Write(actor, "coins", S.wallet);
            syncStats.Invoke(server, new[] { actor });
            Reconcile();
            CheckpointSafe();
            notice = null;
            Logger.LogInfo("Native extraction run started. Coins carried: " + S.wallet);
        }

        private bool IsIssued(object instance)
        {
            var def = itemGet.Invoke(null, new object[] { Game.Id(instance) });
            return Game.Yes(def, "locked") || Game.Yes(def, "personal") || NonTransferable(instance);
        }

        private bool NonTransferable(object instance)
        {
            var def = itemGet.Invoke(null, new object[] { Game.Id(instance) });
            return Game.Yes(def, "conjured") || !string.IsNullOrEmpty(Game.Text(def, "cgOwner"));
        }

        private static bool IsItem(object instance)
        {
            return instance != null && !string.IsNullOrEmpty(Game.Id(instance)) && !Game.Yes(instance, "IsEmpty");
        }

        private static void Explore(object __instance)
        {
            var mod = active;
            if (mod == null || mod.loading || mod.departure || !mod.OwnRun(__instance) ||
                Game.Text(__instance, "phase") != "Explore" || !Game.Yes(mod.actor, "Alive")) return;
            var level = Game.Read(__instance, "Level");
            string id = Game.Id(level);
            string title = Game.Text(level, "title");
            bool hub = id == "hub" || id == "thehub" || title.Equals("The Hub", StringComparison.OrdinalIgnoreCase) ||
                title.StartsWith("The Hub ", StringComparison.OrdinalIgnoreCase);
            if ((id != "level4" && !hub) || mod.offered.Contains(id) || mod.random.Next(100) >= 8) return;
            try { mod.OfferExit(id); }
            catch (Exception error) { mod.Logger.LogWarning(error); }
        }

        private void OfferExit(string levelId)
        {
            var ev = Activator.CreateInstance(Game.TypeOf("EventDef"));
            var optionType = Game.TypeOf("EventOption");
            var outcomeType = Game.TypeOf("Outcome");
            var leave = Activator.CreateInstance(optionType);
            var stay = Activator.CreateInstance(optionType);
            var gone = Activator.CreateInstance(outcomeType);
            var declined = Activator.CreateInstance(outcomeType);
            Game.Write(ev, "id", "extraction_field_exit");
            Game.Write(ev, "title", "臨時撤離點");
            Game.Write(ev, "text", levelId == "level4" ?
                "辦公區盡頭，有人在門邊掛了巡邏隊的識別牌。他們只在這裡多等一會，可以帶你回據點。" :
                "有人在門廊用粉筆畫了集結記號。靠牆的嚮導正清點人數，下一批護送就要出發。");
            Game.Write(leave, "text", "跟著護送人員撤離");
            Game.Write(stay, "text", "留下來繼續探索");
            Game.Write(gone, "text", "你跟上隊伍，把隨身裝備和找到的物資帶回據點。");
            Game.Write(gone, "learn", ExitFlag);
            Game.Write(declined, "text", "你讓出通道，轉身回到原本的路上。");
            Game.Write(leave, "success", gone);
            Game.Write(stay, "success", declined);
            var options = Array.CreateInstance(optionType, 2);
            options.SetValue(leave, 0);
            options.SetValue(stay, 1);
            Game.Write(ev, "options", options);
            offered.Add(levelId);
            beginEvent.Invoke(server, new[] { ev, (object)false });
            Logger.LogInfo("Offered temporary extraction event at " + levelId);
        }

        private static void Outcome(object __instance, object __0)
        {
            var mod = active;
            if (mod != null && mod.OwnRun(__instance) && Game.Text(__0, "learn") == ExitFlag)
                mod.departure = true;
        }

        private static void Ended(object __instance, bool __0, string __1)
        {
            var mod = active;
            if (mod == null || !mod.OwnRun(__instance) || Game.Text(__instance, "phase") != "GameOver") return;
            mod.TrySettle(mod.leaving || Game.Yes(mod.actor, "Alive") && (__0 || !string.IsNullOrEmpty(__1)));
        }

        private void TrySettle(bool alive)
        {
            if (!S.raid) return;
            try
            {
                if (alive) Reconcile();
                int coins = alive ? Math.Max(0, Math.Min(MaxCoins - S.bank, Game.Number(actor, "coins"))) : 0;
                var retained = new HashSet<Cargo>(live.Where(pair => !issued.Contains(pair.Key) && !NonTransferable(pair.Key))
                    .Select(pair => pair.Value));
                Persist(() =>
                {
                    if (alive)
                    {
                        foreach (var piece in S.items.Where(piece => inv.Root(piece) != "stash" &&
                            inv.Root(piece) != "ground" && !retained.Contains(piece)).ToArray())
                            Retire(piece, false);
                        foreach (var pair in live.Where(pair => S.items.Contains(pair.Value)))
                            pair.Value.payload = JsonConvert.SerializeObject(pair.Key);
                    }
                    else if (raidCheckpoint != null)
                    {
                        var safe = raidCheckpoint.items.Where(piece => piece.parent == "safe").ToArray();
                        inv.RemoveRoot("safe");
                        foreach (var item in safe)
                        {
                            var previous = inv.Find(item.key);
                            if (previous != null) inv.Remove(previous);
                            S.items.Add(item);
                        }
                    }
                    S.wallet = coins;
                    inv.Settle(alive);
                    S.outcome = alive ? "撤離成功，裝備與物資已帶回。倉庫硬幣 +" + coins + "。" :
                        "未能撤離，已保留安全箱與倉庫。";
                });
                notice = S.outcome;
                Logger.LogInfo(notice);
                lastResultServer = server;
                reopenLobby = true;
                actor = server = null;
                live.Clear();
                issued.Clear();
                raidCheckpoint = null;
                loading = departure = leaving = false;
                SetOpen(false);
            }
            catch (Exception error)
            {
                Logger.LogError(error);
                retryAt = Time.unscaledTime + 2f;
                lastResultServer = server;
                notice = "撤離存檔寫入失敗。";
                RebindAfterSaveFailure();
            }
        }

        private static bool OpenNativeBag(object __instance)
        {
            var mod = active;
            if (mod == null || !mod.OwnRun(mod.Host) || mod.advancedBag ||
                Game.Text(mod.server, "phase") == "GameOver" || Game.Text(mod.server, "phase") == "Lobby") return true;
            if (!mod.open) mod.SetOpen(true);
            else if (Time.frameCount != mod.openedFrame) mod.SetOpen(false);
            return false;
        }

        private static void NativeBagClosed(object __instance)
        {
            var mod = active;
            if (mod != null && mod.open && mod.Raid && mod.nativeItems != null)
                mod.SetOpen(false);
        }

        private void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            ResetPointer();
            if (!value)
            {
                if (shield != null) shield.SetActive(false);
                CloseNativeStatus();
                return;
            }
            openedFrame = Time.frameCount;
            bagWindows.Clear();
            rightScroll = leftScroll = 0;
            if (Raid) OpenNativeStatus();
            if (shield == null)
            {
                shield = new GameObject("Extraction pointer shield", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                shield.transform.SetParent(transform, false);
                var canvas = shield.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32754;
                var surface = new GameObject("Inventory surface", typeof(RectTransform), typeof(Image));
                surface.transform.SetParent(shield.transform, false);
                shieldRect = surface.GetComponent<RectTransform>();
                surface.GetComponent<Image>().color = Color.clear;
            }
            UpdateShield();
        }

        private void OnDestroy()
        {
            ReleaseSavedDefinitions();
            if (harmony != null) harmony.UnpatchSelf();
            if (active == this) active = null;
            if (shield != null) Destroy(shield);
            if (font != null) Destroy(font);
            foreach (var texture in textures) Destroy(texture);
        }
    }
}
