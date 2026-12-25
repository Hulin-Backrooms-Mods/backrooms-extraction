using System;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using BackroomsWorkshop;

namespace BackroomsExtraction
{
    public sealed partial class Extraction
    {
        private RectTransform nativeItems;
        private object nativeBagUI;
        private readonly Vector3[] paneCorners = new Vector3[4];
        private object UI { get { return Game.Read(game, "ui"); } }
        private bool NativeDetailsOpen { get { return Game.Yes(UI, "infoOpen"); } }

        private void OpenNativeStatus()
        {
            var ui = UI;
            var header = Game.Read(ui, "bagHeader") as Text;
            if (header == null) return;
            nativeItems = header.rectTransform.parent as RectTransform;
            if (nativeItems == null) return;
            nativeBagUI = ui;
            if (!Game.Yes(ui, "bagOpen"))
            {
                advancedBag = true;
                try { Game.Method(ui.GetType(), "OpenBag").Invoke(ui, null); }
                finally { advancedBag = false; }
            }
            nativeItems.gameObject.SetActive(false);
        }

        private void CloseNativeStatus()
        {
            var ui = nativeBagUI;
            if (nativeItems != null) nativeItems.gameObject.SetActive(true);
            nativeItems = null;
            nativeBagUI = null;
            if (ui != null && Game.Yes(ui, "bagOpen"))
                Game.Method(ui.GetType(), "CloseBag").Invoke(ui, null);
        }

        private Rect NativeBounds()
        {
            if (nativeItems == null)
                return new Rect(Screen.width * .35f, Screen.height * .105f, Screen.width * .637f, Screen.height * .875f);
            var canvas = nativeItems.GetComponentInParent<Canvas>(true);
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            nativeItems.GetWorldCorners(paneCorners);
            var lowerLeft = RectTransformUtility.WorldToScreenPoint(camera, paneCorners[0]);
            var upperRight = RectTransformUtility.WorldToScreenPoint(camera, paneCorners[2]);
            return Rect.MinMaxRect(lowerLeft.x, Screen.height - upperRight.y, upperRight.x, Screen.height - lowerLeft.y);
        }

        private void UpdateShield()
        {
            if (shield == null) return;
            shield.SetActive(!NativeDetailsOpen);
            var area = Raid ? NativeBounds() :
                new Rect(Screen.width * .322f, Screen.height * .076f, Screen.width * .678f, Screen.height * .924f);
            shieldRect.anchorMin = new Vector2(area.xMin / Screen.width, 1 - area.yMax / Screen.height);
            shieldRect.anchorMax = new Vector2(area.xMax / Screen.width, 1 - area.yMin / Screen.height);
            shieldRect.offsetMin = shieldRect.offsetMax = Vector2.zero;
        }

        private void ShowNativeDetails(string key)
        {
            var ui = UI;
            var piece = inv.Find(key);
            if (ui == null || !inv.Accessible(piece)) return;
            var instance = Raid ? Native(piece) : JsonConvert.DeserializeObject(piece.payload, instanceType);
            Game.Method(ui.GetType(), "ShowItemInfo", typeof(string), instanceType)
                .Invoke(ui, new[] { piece.item, instance });
            UpdateShield();
        }
    }
}
