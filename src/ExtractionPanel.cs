using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    public sealed partial class Extraction
    {
        private sealed class Region
        {
            internal string Id;
            internal Rect Visible, Grid;
            internal float Cell;
            internal bool Slot;
        }

        private sealed class BagWindow
        {
            internal string Key;
            internal Rect Bounds;
            internal float Scroll;
        }

        private sealed class DropTarget
        {
            internal string Id, Error;
            internal int X, Y;
            internal bool Rotated;
            internal Rect Bounds;
        }

        private static readonly string[] slotNames =
            { "頭部", "身體", "腰帶", "飾品一", "披風", "手套", "腳部", "飾品二", "背包", "右手武器", "左手武器", "額外飾品" };
        private Color night, panel, gridColor, line, ink, muted, gold, green, red;
        private readonly List<Texture2D> textures = new List<Texture2D>();
        private readonly List<Region> regions = new List<Region>();
        private readonly List<BagWindow> bagWindows = new List<BagWindow>();
        private GUIStyle head, body, dim, small, button, highlight, edit, tile, gear, frame, avatar;
        private float rightScroll, leftScroll;
        private string dragKey, menuKey;
        private bool dragRotated, stashTab;
        private bool lobbyTopButton;
        private bool unavailableTab;
        private Vector2 unavailableScroll;
        private Vector2 menuPosition, windowOffset;
        private BagWindow movingWindow;
        private Rect workspace;

        private void OnGUI()
        {
            if (!usable || game == null || NativeDetailsOpen) return;
            bool lobby = LobbyPlayer() != null;
            string phase = Game.Text(Host, "phase");
            bool running = Raid && phase != "GameOver" && phase != "Lobby";
            bool result = phase == "GameOver" && ReferenceEquals(Host, lastResultServer) && inv != null;
            if (!lobby && !running && !result) return;
            if (font == null) Styles();
            int depthBefore = GUI.depth;
            var matrixBefore = GUI.matrix;
            GUI.depth = -75;
            float scale = Mathf.Min(1.45f, Mathf.Min(Screen.width / 1200f, Screen.height / 700f));
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale, h = Screen.height / scale;
            try
            {
                if (lobby)
                {
                    float width = Mathf.Min(136, w * .103f);
                    lobbyTopButton = (w * .229f + width) * scale + 12 <= Screen.width * .448f - 172;
                    var entry = lobbyTopButton ? new Rect(w * .229f, 9, width, 32) :
                        new Rect(w - width - 15, h * .087f, width, 32);
                    string label = open ? "收合倉庫" : armed ? "打開倉庫" : "搜打撤模式";
                    if ((lobbyTopButton || !open) && GUI.Button(entry, label, armed ? highlight : button))
                        pending = open ? (Action)(() => SetOpen(false)) : OpenMode;
                    if (!open && inv == null && !string.IsNullOrEmpty(notice))
                        GUI.Label(new Rect(entry.x, 43, 240, 24), notice, small);
                }
                if (result)
                    Caption(new Rect(w * .25f, h - 45, w * .50f, 31), notice ?? S.outcome);
                if (!open || (!lobby && !running)) return;
                if (running)
                {
                    var native = NativeBounds();
                    workspace = new Rect(native.x / scale, native.y / scale, native.width / scale, native.height / scale);
                }
                else workspace = Rect.MinMaxRect(w * .322f + 3, h * .076f + 4, w - 10, h - 10);
                if (workspace.width > 280 && workspace.height > 250) DrawWorkspace(running);
            }
            finally
            {
                GUI.matrix = matrixBefore;
                GUI.depth = depthBefore;
            }
        }

        private void DrawWorkspace(bool running)
        {
            regions.Clear();
            var p = workspace;
            Draw(p, night);
            GUI.Box(p, GUIContent.none, frame);
            var content = new Rect(p.x + 10, p.y + 9, p.width - 20, p.height - 47);
            var evt = Event.current;
            bool guiEnabled = GUI.enabled;
            if (evt.isMouse && (menuKey != null || bagWindows.Any(window => window.Bounds.Contains(evt.mousePosition))))
                GUI.enabled = false;
            if (running) DrawAdventure(content);
            else DrawLobby(content);
            GUI.enabled = guiEnabled;
            Caption(new Rect(p.x + 10, p.yMax - 31, p.width - 20, 25),
                string.IsNullOrEmpty(notice) ? "拖曳移動　Ctrl＋左鍵快速移動　拖曳時按 R 旋轉" : notice);

            if (dragKey != null && evt.type == EventType.KeyDown && evt.keyCode == KeyCode.R)
            {
                dragRotated = !dragRotated;
                evt.Use();
            }
            DrawBagWindows();
            if (menuKey != null) DrawMenu();
            if (dragKey != null) DrawDrag(evt.mousePosition);
            HandlePointer(evt);
        }

        private void Caption(Rect area, string text)
        {
            Draw(area, night);
            GUI.Label(new Rect(area.x + 6, area.y + 4, area.width - 12, area.height - 5), text, small);
        }

        private void DrawLobby(Rect area)
        {
            float gap = 10;
            float split = Mathf.Round(area.width * .54f);
            var left = new Rect(area.x, area.y, split - gap, area.height);
            var right = Rect.MinMaxRect(left.xMax + gap, area.y, area.xMax, area.yMax - 44);
            DrawLobbyStatus(new Rect(left.x, left.y, left.width, 94));
            DrawEquipment(Rect.MinMaxRect(left.x, left.y + 103, left.xMax, area.yMax - 44), false);
            DrawStash(right);
            var toolbar = new Rect(area.x, area.yMax - 36, area.width, 34);
            bool ready = Game.Yes(game, "LocalReady");
            if (GUI.Button(new Rect(toolbar.x, toolbar.y, 135, 32), "返回原版模式", button))
                pending = () => { armed = false; SetOpen(false); };
            if (GUI.Button(new Rect(toolbar.xMax - 128, toolbar.y, 128, 32), ready ? "取消準備" : "準備出發", highlight))
                pending = () => Game.Method(game.GetType(), "SetReady", typeof(bool)).Invoke(game, new object[] { !ready });
            if (!lobbyTopButton)
            {
                if (GUI.Button(new Rect(toolbar.x + 145, toolbar.y, 93, 32), "收合倉庫", button))
                    pending = () => SetOpen(false);
            }
            else GUI.Label(new Rect(toolbar.x + 145, toolbar.y + 6, toolbar.width - 283, 23),
                ready ? "使用上方「開始冒險」進入戰局" : "選好角色與出勤裝備後準備出發", small);
        }

        private void DrawLobbyStatus(Rect area)
        {
            GUI.Box(area, GUIContent.none, frame);
            var player = LobbyPlayer();
            GUI.Label(new Rect(area.x + 12, area.y + 7, area.width - 24, 26), "角色狀態", head);
            int hp = Game.Number(player, "MaxHpNow"), mind = Game.Number(player, "MaxSanityNow");
            float width = (area.width - 36) * .5f;
            DrawMeter(new Rect(area.x + 12, area.y + 38, width, 40), "體力上限  " + hp, Tone("Hp", red));
            DrawMeter(new Rect(area.x + 24 + width, area.y + 38, width, 40), "理智上限  " + mind, Tone("Sanity", gold));
        }

        private void DrawMeter(Rect area, string label, Color color)
        {
            GUI.Label(new Rect(area.x, area.y, area.width, 23), label, body);
            Draw(new Rect(area.x, area.y + 28, area.width, 8), color);
        }

        private void DrawAdventure(Rect area)
        {
            float kitHeight = Mathf.Clamp(area.height * .57f, 228, 335);
            var kit = new Rect(area.x, area.y, area.width, kitHeight);
            DrawEquipment(kit, true);
            var nearby = Rect.MinMaxRect(area.x, kit.yMax + 8, area.xMax, area.yMax);
            GUI.Box(nearby, GUIContent.none, frame);
            float x = nearby.x + 10, y = nearby.y + 9, w = nearby.width - 20;
            float buttonWidth = Mathf.Min(138, w / 3 - 10);
            if (GUI.Button(new Rect(x, y, buttonWidth, 28), "地上的東西", stashTab ? button : highlight))
            { stashTab = false; rightScroll = 0; }
            if (GUI.Button(new Rect(x + buttonWidth + 7, y, buttonWidth, 28), "倉庫（鎖定）", stashTab ? highlight : button))
            { stashTab = true; ResetPointer(); }
            if (GUI.Button(new Rect(nearby.xMax - buttonWidth - 10, y, buttonWidth, 28), "更多原版操作", button))
                pending = OpenAdvancedBag;
            if (stashTab)
                GUI.Label(new Rect(x, y + 41, w, 25), "撤離後可在大廳開啟倉庫。", dim);
            else
            {
                float cell = Mathf.Min(47, (w - 15) / 10);
                DrawGrid("ground", new Rect(x, y + 39, cell * 10, Mathf.Max(25, nearby.height - 59)), cell, ref rightScroll);
            }
        }

        private void DrawEquipment(Rect area, bool running)
        {
            GUI.Box(area, GUIContent.none, frame);
            GUI.Label(new Rect(area.x + 10, area.y + 8, area.width - 20, 27), "出勤裝備", head);
            var inner = Rect.MinMaxRect(area.x + 10, area.y + 42, area.xMax - 10, area.yMax - 10);
            float seam = Mathf.Round(inner.width * (running ? .55f : .56f));
            Rect slots = new Rect(inner.x, inner.y, seam - 9, inner.height);
            Rect pack = Rect.MinMaxRect(slots.xMax + 12, inner.y, inner.xMax, inner.yMax);
            float row = Mathf.Clamp((slots.height - 10) / 6 - 4, 25, 39);
            float center = Mathf.Min(43, slots.width * .24f);
            float side = (slots.width - center - 10) * .5f;
            DrawFigure(new Rect(slots.x + side + 4, slots.y + 9, center, row * 3.3f));
            for (int i = 0; i < 8; i++)
                DrawSlot(i, new Rect(i < 4 ? slots.x : slots.xMax - side, slots.y + (i % 4) * (row + 4), side, row));
            float hands = slots.y + 4 * (row + 4);
            DrawSlot(9, new Rect(slots.x, hands, slots.width, row));
            DrawSlot(10, new Rect(slots.x, hands + row + 4, slots.width, row));
            if (inv.Inside("@Trinket3").Any()) DrawSlot(11, new Rect(slots.x, hands + 2 * (row + 4), slots.width, row));

            float safeCell = Mathf.Min(28, (pack.width - 16) / 6);
            float safeX = pack.xMax - safeCell * 2 - 3;
            GUI.Label(new Rect(safeX - 4, pack.y, safeCell * 2 + 12, 22), "安全箱", small);
            float safeScroll = 0;
            DrawGrid("safe", new Rect(safeX, pack.y + 19, safeCell * 2, safeCell * 2), safeCell, ref safeScroll);
            float bagY = pack.y;
            DrawSlot(8, new Rect(pack.x, bagY, safeX - pack.x - 9, row));
            var worn = inv.WornBag();
            if (worn == null)
            {
                GUI.Label(new Rect(pack.x, bagY + row + 5, pack.width, 35), "拖入背包以裝備", small);
                return;
            }
            int cols, rows;
            if (!inv.Size(worn.key, out cols, out rows)) return;
            float cell = Mathf.Min(40, (pack.width - 13) / cols);
            float bagTop = Mathf.Max(bagY + row + 28, pack.y + 25 + safeCell * 2);
            GUI.Label(new Rect(pack.x, bagY + row + 6, pack.width, 19), inv.BagSize(worn), small);
            DrawGrid(worn.key, new Rect(pack.x, bagTop, cell * cols, Mathf.Max(24, Mathf.Min(rows * cell, pack.yMax - bagTop))), cell, ref leftScroll);
        }

        private void DrawFigure(Rect area)
        {
            float mid = area.center.x;
            GUI.Box(new Rect(mid - area.width * .20f, area.y, area.width * .4f, area.height * .24f), GUIContent.none, avatar);
            GUI.Box(new Rect(mid - area.width * .32f, area.y + area.height * .22f, area.width * .64f, area.height * .43f), GUIContent.none, avatar);
            GUI.Box(new Rect(mid - area.width * .48f, area.y + area.height * .25f, area.width * .17f, area.height * .42f), GUIContent.none, avatar);
            GUI.Box(new Rect(mid + area.width * .31f, area.y + area.height * .25f, area.width * .17f, area.height * .42f), GUIContent.none, avatar);
            GUI.Box(new Rect(mid - area.width * .26f, area.y + area.height * .59f, area.width * .22f, area.height * .4f), GUIContent.none, avatar);
            GUI.Box(new Rect(mid + area.width * .04f, area.y + area.height * .59f, area.width * .22f, area.height * .4f), GUIContent.none, avatar);
        }

        private void DrawSlot(int index, Rect area)
        {
            string id = "@" + Inventory.Slots[index];
            var item = inv.Inside(id).FirstOrDefault();
            Draw(area, item == null ? gridColor : Tone("CardActive", panel));
            Stroke(area, item == null ? line : gold);
            GUI.Label(new Rect(area.x + 4, area.y + 2, area.width - 8, 18), slotNames[index], small);
            if (item != null && item.key != dragKey)
                GUI.Label(new Rect(area.x + 4, area.y + 17, area.width - 8, area.height - 17), inv.Definition(item).Name, gear);
            regions.Add(new Region { Id = id, Visible = area, Grid = area, Slot = true });
        }

        private void DrawStash(Rect area)
        {
            GUI.Box(area, GUIContent.none, frame);
            float x = area.x + 10, y = area.y + 8, w = area.width - 20;
            GUI.Label(new Rect(x, y, w - 60, 26), unavailableTab ? "待辨識物品" : vendor ? "商人" : "倉庫  10×50", head);
            if (GUI.Button(new Rect(area.xMax - 65, y, 55, 26), vendor ? "倉庫" : "商人", button))
            { vendor = !vendor && !unavailableTab; unavailableTab = false; rightScroll = 0; ResetPointer(); }
            if (S.unavailable.Count > 0 && GUI.Button(new Rect(area.xMax - 157, y, 84, 26),
                unavailableTab ? "回倉庫" : "待辨識 " + S.unavailable.Count, button))
            { unavailableTab = !unavailableTab; vendor = false; ResetPointer(); }
            if (unavailableTab)
            {
                GUI.Label(new Rect(x, y + 35, w, 44), "缺少原始物品定義。存檔仍保留這些紀錄。", dim);
                var list = new Rect(x, y + 79, w, Mathf.Max(28, area.height - 95));
                unavailableScroll = GUI.BeginScrollView(list, unavailableScroll,
                    new Rect(0, 0, w - 16, S.unavailable.Count * 78));
                for (int i = 0; i < S.unavailable.Count; i++)
                {
                    var entry = S.unavailable[i];
                    var saved = Newtonsoft.Json.Linq.JObject.Parse(entry.payload ?? "{}");
                    float offset = i * 78;
                    Draw(new Rect(0, offset, w - 17, 73), gridColor);
                    GUI.Label(new Rect(6, offset + 4, w - 28, 20),
                        entry.item.StartsWith("workshop_", StringComparison.Ordinal) ? "自訂裝備" : "物品", body);
                    GUI.Label(new Rect(6, offset + 27, w - 28, 20), entry.item, small);
                    GUI.Label(new Rect(6, offset + 48, w - 28, 20),
                        "剩餘耐久 " + (saved["uses"] ?? "—") + "　詞條 " + (saved["affixes"] ?? "—"), small);
                }
                GUI.EndScrollView();
                return;
            }
            GUI.Label(new Rect(x, y + 35, w - 53, 22), "硬幣 " + S.bank + "　攜帶", body);
            funds = GUI.TextField(new Rect(area.xMax - 59, y + 32, 49, 26), funds, 8, edit);
            if (vendor) DrawVendor(new Rect(x, y + 69, w, area.height - 83));
            else DrawGrid("stash", new Rect(x, y + 68, w - 14, area.height - 84), (w - 14) / 10, ref rightScroll);
        }

        private void DrawVendor(Rect area)
        {
            float y = area.y;
            foreach (var item in vendorItems)
            {
                if (y + 46 > area.yMax) break;
                Draw(new Rect(area.x, y, area.width, 44), gridColor);
                GUI.Label(new Rect(area.x + 6, y + 1, area.width - 83, 23), item.Name, body);
                GUI.Label(new Rect(area.x + 6, y + 23, area.width - 83, 21), item.Bag ? "內部 " + item.BagW + "×" + item.BagH : item.Kind, small);
                if (GUI.Button(new Rect(area.xMax - 73, y + 6, 67, 30), "買入 " + item.Price, button))
                    QueueChange(() => Buy(item));
                y += 48;
            }
        }

        private void OpenAdvancedBag()
        {
            var ui = UI;
            if (ui == null) return;
            SetOpen(false);
            advancedBag = true;
            try { Game.Method(ui.GetType(), "OpenBag").Invoke(ui, null); }
            finally { advancedBag = false; }
        }

        private void OpenBagWindow(string key, Vector2 position)
        {
            var window = bagWindows.FirstOrDefault(row => row.Key == key);
            if (window != null) bagWindows.Remove(window);
            else window = new BagWindow { Key = key, Bounds = new Rect(position.x + 12, position.y + 12, 0, 0) };
            bagWindows.Add(window);
        }

        private void DrawBagWindows()
        {
            var evt = Event.current;
            bagWindows.RemoveAll(window => !inv.Accessible(inv.Find(window.Key)));
            if (movingWindow != null && !bagWindows.Contains(movingWindow)) movingWindow = null;
            if (movingWindow != null && evt.type == EventType.MouseDrag)
            {
                movingWindow.Bounds.position = evt.mousePosition - windowOffset;
                evt.Use();
            }
            if (movingWindow != null && evt.type == EventType.MouseUp)
            {
                movingWindow = null;
                evt.Use();
            }
            foreach (var window in bagWindows.ToArray())
            {
                int cols, rows;
                if (!inv.Size(window.Key, out cols, out rows)) continue;
                const float cell = 37;
                float contentHeight = Mathf.Min(rows * cell, workspace.height - 70);
                var bounds = window.Bounds;
                bounds.width = cols * cell + 28;
                bounds.height = contentHeight + 54;
                bounds.x = Mathf.Clamp(bounds.x, workspace.x + 3, workspace.xMax - bounds.width - 3);
                bounds.y = Mathf.Clamp(bounds.y, workspace.y + 3, workspace.yMax - bounds.height - 3);
                window.Bounds = bounds;
                Draw(bounds, night);
                GUI.Box(bounds, GUIContent.none, frame);
                var holder = inv.Find(window.Key);
                var titleBar = new Rect(bounds.x + 7, bounds.y + 5, bounds.width - 36, 24);
                GUI.Label(titleBar, inv.Definition(holder).Name, body);
                if (GUI.Button(new Rect(bounds.xMax - 28, bounds.y + 5, 22, 23), "×", button))
                { bagWindows.Remove(window); continue; }
                GUI.Label(new Rect(bounds.x + 7, bounds.y + 29, bounds.width - 14, 18), inv.BagSize(holder), small);
                // A blank area of the window also blocks dropping into a grid obscured by it.
                regions.Add(new Region { Visible = bounds });
                DrawGrid(window.Key, new Rect(bounds.x + 7, bounds.y + 47, cols * cell, contentHeight), cell, ref window.Scroll);
            }
            if (evt.type != EventType.MouseDown || evt.button != 0 || menuKey != null) return;
            var front = bagWindows.LastOrDefault(window => window.Bounds.Contains(evt.mousePosition));
            if (front == null) return;
            bagWindows.Remove(front);
            bagWindows.Add(front);
            if (evt.mousePosition.y <= front.Bounds.y + 28 && evt.mousePosition.x < front.Bounds.xMax - 32)
            {
                movingWindow = front;
                windowOffset = evt.mousePosition - front.Bounds.position;
                evt.Use();
            }
        }

        private void DrawGrid(string id, Rect visible, float cell, ref float scroll)
        {
            int w, h;
            if (!inv.Size(id, out w, out h) || cell <= 0) return;
            float fullHeight = h * cell;
            float max = Mathf.Max(0, fullHeight - visible.height);
            var evt = Event.current;
            if (max > 0)
            {
                if (GUI.enabled && visible.Contains(evt.mousePosition) && menuKey == null)
                {
                    if (evt.type == EventType.ScrollWheel)
                    {
                        scroll = Mathf.Clamp(scroll + evt.delta.y * 25, 0, max);
                        evt.Use();
                    }
                    if (dragKey != null && evt.type == EventType.MouseDrag)
                    {
                        if (evt.mousePosition.y < visible.y + 21) scroll -= cell;
                        if (evt.mousePosition.y > visible.yMax - 21) scroll += cell;
                    }
                }
                scroll = GUI.VerticalScrollbar(new Rect(visible.xMax + 2, visible.y, 11, visible.height),
                    Mathf.Clamp(scroll, 0, max), visible.height, 0, fullHeight);
            }
            else scroll = 0;
            var actual = new Rect(visible.x, visible.y - scroll, w * cell, fullHeight);
            regions.Add(new Region { Id = id, Visible = visible, Grid = actual, Cell = cell });
            GUI.BeginGroup(visible);
            Draw(new Rect(0, 0, actual.width, visible.height), gridColor);
            for (int col = 0; col <= w; col++) Draw(new Rect(col * cell, 0, 1, visible.height), line);
            for (int row = Mathf.FloorToInt(scroll / cell); row <= h && row * cell - scroll <= visible.height; row++)
                Draw(new Rect(0, row * cell - scroll, actual.width, 1), line);
            foreach (var piece in inv.Inside(id))
            {
                if (piece.key == dragKey) continue;
                var item = inv.Definition(piece);
                var box = new Rect(piece.x * cell, piece.y * cell - scroll,
                    Inventory.Width(item, piece.rotated) * cell, Inventory.Height(item, piece.rotated) * cell);
                if (box.yMax > 0 && box.y < visible.height) DrawTile(box, item, false, piece);
            }
            int split = inv.Divider(id);
            if (split > 0)
            {
                Draw(new Rect(0, split * cell - scroll - 2, actual.width, 5), night);
                Draw(new Rect(0, split * cell - scroll, actual.width, 1), gold);
            }
            GUI.EndGroup();
        }

        private void DrawTile(Rect box, Item item, bool ghost, Cargo piece = null)
        {
            Color fill = item.Bag ? new Color(.35f,.28f,.12f) :
                item.Slot == "Weapon" ? new Color(.30f,.27f,.16f) :
                item.Usable ? new Color(.28f,.30f,.17f) : new Color(.25f,.22f,.14f);
            fill.a = ghost ? .58f : .97f;
            var inside = new Rect(box.x + 1, box.y + 1, box.width - 2, box.height - 2);
            Draw(inside, fill);
            Stroke(inside, item.Bag ? gold : line);
            GUI.Label(new Rect(box.x + 3, box.y + 3, box.width - 6, box.height - 4), item.Name, tile);
            if (piece == null || box.height < 54) return;
            string status = inv.BagSize(piece);
            if (!item.Bag)
            {
                object instance = Raid ? Native(piece) : null;
                int uses = Game.Number(instance, "uses");
                status = uses > 0 ? (item.Slot == "Ammo" ? "×" : "") + uses : item.Kind;
            }
            GUI.Label(new Rect(box.x + 3, box.yMax - 17, box.width - 6, 16), status, small);
        }

        private void ResetPointer()
        {
            dragKey = menuKey = null;
            movingWindow = null;
        }

        private void QueueChange(Action action) { pending = () => { if (Raid) action(); else Persist(action); }; }

        private Cargo Hit(Region region, Vector2 mouse)
        {
            if (region == null || region.Id == null) return null;
            if (region.Slot) return inv.Inside(region.Id).FirstOrDefault();
            int x = Mathf.FloorToInt((mouse.x - region.Grid.x) / region.Cell);
            int y = Mathf.FloorToInt((mouse.y - region.Grid.y) / region.Cell);
            return inv.Inside(region.Id).FirstOrDefault(piece =>
            {
                var item = inv.Definition(piece);
                return x >= piece.x && x < piece.x + Inventory.Width(item, piece.rotated) &&
                    y >= piece.y && y < piece.y + Inventory.Height(item, piece.rotated);
            });
        }

        private Region At(Vector2 mouse) { return regions.LastOrDefault(region => region.Visible.Contains(mouse)); }

        private Rect TileBounds(Region region, int x, int y, Item item, bool rotated)
        {
            if (region.Slot) return region.Visible;
            return new Rect(region.Grid.x + x * region.Cell, region.Grid.y + y * region.Cell,
                Inventory.Width(item, rotated) * region.Cell, Inventory.Height(item, rotated) * region.Cell);
        }

        private DropTarget Target(Cargo piece, Region region, Vector2 mouse)
        {
            var result = new DropTarget { Rotated = dragRotated };
            if (region == null || region.Id == null)
            {
                result.Error = "請拖到可用的格子。";
                return result;
            }
            var holder = Hit(region, mouse);
            if (holder != null && holder != piece && inv.Definition(holder).Bag)
            {
                result.Id = holder.key;
                result.Bounds = TileBounds(region, holder.x, holder.y, inv.Definition(holder), holder.rotated);
                int x, y;
                bool turn;
                if (!inv.FindSpace(piece, holder.key, dragRotated, out x, out y, out turn))
                {
                    result.Error = "背包沒有可用格子，或已達三層上限。";
                    return result;
                }
                result.X = x; result.Y = y; result.Rotated = turn;
            }
            else
            {
                result.Id = region.Id;
                if (!region.Slot)
                {
                    result.X = Mathf.FloorToInt((mouse.x - region.Grid.x) / region.Cell);
                    result.Y = Mathf.FloorToInt((mouse.y - region.Grid.y) / region.Cell);
                }
                result.Bounds = TileBounds(region, result.X, result.Y, inv.Definition(piece), dragRotated);
            }
            result.Error = CheckMove(piece, result.Id, result.X, result.Y, result.Rotated);
            return result;
        }

        private void DrawDrag(Vector2 mouse)
        {
            var piece = inv.Find(dragKey);
            if (piece == null) return;
            var region = At(mouse);
            var target = Target(piece, region, mouse);
            float cell = region == null || region.Slot || region.Cell <= 0 ? 36 : region.Cell;
            if (region != null && target.Id != null)
            {
                var bounds = Rect.MinMaxRect(Mathf.Max(target.Bounds.xMin, region.Visible.xMin),
                    Mathf.Max(target.Bounds.yMin, region.Visible.yMin),
                    Mathf.Min(target.Bounds.xMax, region.Visible.xMax),
                    Mathf.Min(target.Bounds.yMax, region.Visible.yMax));
                if (bounds.width > 1 && bounds.height > 1) Stroke(bounds, target.Error == null ? green : red, 2);
            }
            var item = inv.Definition(piece);
            DrawTile(new Rect(mouse.x + 7, mouse.y + 7, Inventory.Width(item, dragRotated) * cell,
                Inventory.Height(item, dragRotated) * cell), item, true);
        }

        private void HandlePointer(Event evt)
        {
            if (evt.type == EventType.MouseDrag && dragKey != null) { evt.Use(); return; }
            if (evt.type == EventType.MouseUp && evt.button == 0 && dragKey != null)
            {
                string key = dragKey;
                dragKey = null;
                var piece = inv.Find(key);
                if (piece != null)
                {
                    var dest = Target(piece, At(evt.mousePosition), evt.mousePosition);
                    if (dest.Error != null) notice = dest.Error;
                    else pending = () => Move(inv.Find(key), dest.Id, dest.X, dest.Y, dest.Rotated);
                }
                evt.Use();
                return;
            }
            if (evt.type != EventType.MouseDown) return;
            if (menuKey != null) { menuKey = null; evt.Use(); return; }
            var item = Hit(At(evt.mousePosition), evt.mousePosition);
            if (item == null) return;
            if (evt.button == 1)
            {
                menuKey = item.key;
                menuPosition = evt.mousePosition;
                evt.Use();
            }
            else if (evt.button == 0)
            {
                if (evt.control || (UnityEngine.InputSystem.Keyboard.current != null &&
                    UnityEngine.InputSystem.Keyboard.current.ctrlKey.isPressed))
                    pending = () => QuickMove(item.key);
                else
                {
                    dragKey = item.key;
                    dragRotated = item.rotated;
                }
                evt.Use();
            }
        }

        private void DrawMenu()
        {
            var piece = inv.Find(menuKey);
            if (!inv.Accessible(piece)) { menuKey = null; return; }
            var item = inv.Definition(piece);
            var actions = new List<KeyValuePair<string, Action>> { Menu("顯示詳情", () => pending = () => ShowNativeDetails(piece.key)) };
            if (item.Bag) actions.Add(Menu("打開背包", () => OpenBagWindow(piece.key, menuPosition)));
            if (Raid && item.Usable && inv.Root(piece) != "ground")
                actions.Add(Menu(item.Water > 0 ? "喝" : item.Food > 0 ? "吃" : "使用", () => pending = () => Use(piece)));
            if (Raid && CanMove && inv.Root(piece) != "ground")
                actions.Add(Menu("放到地上", () => pending = () =>
                {
                    if (!MoveToFirstSpace(piece, "ground")) throw new InvalidOperationException("地面沒有足夠格子。");
                }));
            if (!Raid && inv.Root(piece) == "stash")
                actions.Add(Menu("出售  " + Math.Max(1, item.Price / 2) + " 枚", () => QueueChange(() =>
                {
                    if (inv.Inside(piece.key).Any()) throw new InvalidOperationException("請先清空背包再出售。");
                    inv.Remove(piece);
                    S.bank = Math.Min(MaxCoins, S.bank + Math.Max(1, item.Price / 2));
                    notice = "已出售「" + item.Name + "」。";
                })));
            float height = 50 + 31 * actions.Count;
            var area = new Rect(Mathf.Clamp(menuPosition.x, workspace.x + 5, workspace.xMax - 181),
                Mathf.Clamp(menuPosition.y, workspace.y + 5, workspace.yMax - height - 5), 176, height);
            Draw(area, night);
            GUI.Box(area, GUIContent.none, frame);
            GUI.Label(new Rect(area.x + 7, area.y + 4, 162, 22), item.Name, body);
            GUI.Label(new Rect(area.x + 7, area.y + 26, 162, 20), item.Kind + "  " + item.W + "×" + item.H, small);
            for (int i = 0; i < actions.Count; i++)
                if (GUI.Button(new Rect(area.x + 7, area.y + 46 + i * 31, 162, 27), actions[i].Key, button))
                { menuKey = null; actions[i].Value(); }
        }

        private static KeyValuePair<string, Action> Menu(string label, Action action) { return new KeyValuePair<string, Action>(label, action); }

        private static void Draw(Rect area, Color color)
        {
            Color before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = before;
        }

        private static void Stroke(Rect area, Color color, int n = 1)
        {
            Draw(new Rect(area.x, area.y, area.width, n), color);
            Draw(new Rect(area.x, area.yMax - n, area.width, n), color);
            Draw(new Rect(area.x, area.y, n, area.height), color);
            Draw(new Rect(area.xMax - n, area.y, n, area.height), color);
        }

        private Color Tone(string field, Color fallback)
        {
            var value = Game.Read(Game.TypeOf("Palette"), field);
            return value is Color ? (Color)value : fallback;
        }

        private Texture2D Surface(Color top, Color bottom, Color border, int radius)
        {
            const int span = 28;
            var texture = new Texture2D(span, span);
            var colors = new Color[span * span];
            for (int y = 0; y < span; y++)
                for (int x = 0; x < span; x++)
                {
                    float dx = Mathf.Max(0, radius - Mathf.Min(x, span - 1 - x));
                    float dy = Mathf.Max(0, radius - Mathf.Min(y, span - 1 - y));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    colors[y * span + x] = dist > radius + .1f ? Color.clear :
                        dist > radius - 1.1f || x == 0 || y == 0 || x == span - 1 || y == span - 1 ? border :
                        Color.Lerp(bottom, top, y / (float)(span - 1));
                }
            texture.SetPixels(colors);
            texture.Apply();
            textures.Add(texture);
            return texture;
        }

        private GUIStyle Label(int size, Color tint, bool bold, bool wrap = false)
        {
            return new GUIStyle(GUI.skin.label)
            {
                font = font, fontSize = size, wordWrap = wrap, clipping = TextClipping.Clip,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(0, 0, 0, 0), normal = { textColor = tint }
            };
        }

        private void Styles()
        {
            var label = Game.Read(UI, "bagName") as Text;
            font = Font.CreateDynamicFontFromOSFont(new[] { label != null && label.font != null ? label.font.name : "Microsoft JhengHei",
                "Microsoft JhengHei", "Segoe UI" }, 17);
            night = Tone("PanelDark", new Color(.11f,.09f,.04f)); night.a = 1;
            panel = Tone("Card", new Color(.17f,.14f,.05f)); panel.a = 1;
            gridColor = Tone("InputBackground", new Color(.12f,.105f,.047f)); gridColor.a = 1;
            ink = Tone("Text", new Color(.89f,.84f,.61f));
            muted = Color.Lerp(Tone("Dim", ink), ink, .54f);
            gold = Tone("Accent", new Color(.86f,.75f,.32f));
            line = Color.Lerp(Tone("Border", gold), gridColor, .20f); line.a = .9f;
            green = Tone("Heal", new Color(.57f,.8f,.38f));
            red = Tone("Danger", new Color(.95f,.31f,.21f));
            head = Label(19, gold, true);
            body = Label(14, ink, true);
            dim = Label(14, muted, false, true);
            small = Label(12, muted, false);
            tile = Label(12, ink, true, true);
            gear = Label(12, ink, false, true);
            frame = new GUIStyle { border = new RectOffset(8, 8, 8, 8) };
            frame.normal.background = Surface(panel, panel, line, 7);
            avatar = new GUIStyle { border = new RectOffset(6, 6, 6, 6) };
            var silhouette = Color.Lerp(panel, gold, .23f);
            avatar.normal.background = Surface(silhouette, silhouette, Color.Lerp(panel, gold, .36f), 5);
            button = new GUIStyle(GUI.skin.button)
            {
                font = font, fontSize = 13, fontStyle = FontStyle.Bold,
                border = new RectOffset(8, 8, 8, 8), clipping = TextClipping.Clip
            };
            var fill = Tone("Button", panel);
            button.normal.background = Surface(Color.Lerp(fill, gold, .13f), fill, line, 6);
            button.hover.background = Surface(Color.Lerp(fill, gold, .28f), fill, gold, 6);
            button.active.background = Surface(fill, night, gold, 6);
            button.normal.textColor = button.hover.textColor = button.active.textColor = ink;
            highlight = new GUIStyle(button);
            var selected = Tone("ButtonChosen", fill);
            highlight.normal.background = Surface(Color.Lerp(selected, gold, .26f), selected, gold, 6);
            highlight.normal.textColor = ink;
            edit = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 15, padding = new RectOffset(6, 4, 4, 4),
                border = new RectOffset(6, 6, 6, 6) };
            edit.normal.background = edit.focused.background = Surface(gridColor, gridColor, line, 4);
            edit.normal.textColor = edit.focused.textColor = ink;
        }
    }
}
