using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using BepInEx.Configuration;

namespace DarkerThanDarkness
{
    public sealed partial class Plugin
    {
        private ConfigEntry<string> backgroundMode;
        private ConfigEntry<bool> hitFlashEnabled;
        private ConfigEntry<float> visualStrength;
        private static object visualUI, visualSnapshot;
        private static GameObject visualCanvas;
        private static RectTransform visualRoot;
        private static RawImage backgroundLayer, flowLayer, flashLayer, blurLayer;
        private static Texture2D cloudTexture, flashTexture, blurTexture;
        private static Sprite softRing, smokePuff, meteorGlow;
        private static float flashStart = -10f, lastFlash = -10f, waveStart = -10f;
        private static int waveKind = -1;
        private static bool flashPending, visualFailed;
        private static readonly Dictionary<long, List<RawImage>> SmokeLayers = new Dictionary<long, List<RawImage>>();
        private static readonly Dictionary<RectTransform, Vector3> ShakeOriginals = new Dictionary<RectTransform, Vector3>();
        private static RectTransform hitCard, waveRoot;
        private static float cardHit = -10f;
        private static float blurStart = -10f;
        private static readonly Dictionary<RectTransform, float> PlayerHits = new Dictionary<RectTransform, float>();
        private static Quaternion warpRotation;
        private static Vector3 warpScale;
        private static RectTransform warpedRoot;
        private static void VisualError(Exception e)
        {
            if (visualFailed) return;
            visualFailed = true;
            if (instance != null) instance.Logger.LogWarning("DTD visual effects disabled: " + e);
        }

        private void InitVisualSettings()
        {
            backgroundMode = Config.Bind("Visuals", "Background", "Flow", "Flow 為赤黑流雲，Torii 為鳥居旋轉。戰鬥中按 F10 切換。");
            hitFlashEnabled = Config.Bind("Visuals", "RedBlackHitFlash", true, "命中時短暫顯示紅黑畫面。");
            visualStrength = Config.Bind("Visuals", "Intensity", 0.8f, new ConfigDescription("震動與閃屏強度。", new AcceptableValueRange<float>(0f, 1f)));
        }
        private static void VisualCards(object ui, object snapshot)
        {
            visualUI = ui;
            visualSnapshot = snapshot;
            hitCard = null;
            var cards = Read(ui, "enemyCards") as IList;
            var views = snapshot == null ? null : Read(snapshot, "enemies") as IList;
            if (cards == null || views == null) return;
            for (int i = 0; i < Math.Min(cards.Count, views.Count); i++)
                if ((string)Read(views[i], "enemyId") == BossId)
                    hitCard = Read(cards[i], "root") as RectTransform;
        }
        private static void VisualFire(object fx)
        {
            string target = (string)Read(fx, "target");
            string who = (string)Read(fx, "who");
            if (Read(fx, "type").ToString() == "Attack" && target == "紅衣少女" && who != "紅衣少女")
            {
                cardHit = Time.unscaledTime;
                if (instance.hitFlashEnabled.Value && !flashPending && Time.unscaledTime - lastFlash > .55f)
                {
                    flashPending = true;
                    instance.StartCoroutine(instance.CaptureHitFlash());
                }
            }
        }
        private static void EnsureVisualCanvas()
        {
            if (visualCanvas != null) return;
            visualCanvas = new GameObject("Darker Than Darkness visuals", typeof(RectTransform), typeof(Canvas));
            UnityEngine.Object.DontDestroyOnLoad(visualCanvas);
            var canvas = visualCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 31990;
            visualRoot = (RectTransform)visualCanvas.transform;
        }
        private static RawImage RawLayer(string name)
        {
            EnsureVisualCanvas();
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform)go.transform;
            rect.SetParent(visualRoot, false);
            var img = go.GetComponent<RawImage>();
            img.raycastTarget = false;
            return img;
        }
        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero;
        }
        private static Vector2 ScreenPoint(RectTransform r)
        {
            return RectTransformUtility.WorldToScreenPoint(null, r.TransformPoint(r.rect.center));
        }
        private static RectTransform PlayerCard(string name)
        {
            if (visualUI == null) return null;
            var cards = Read(visualUI, "partyCards") as IList;
            if (cards == null) return null;
            RectTransform fallback = null;
            foreach (var c in cards)
            {
                var r = Read(c, "root") as RectTransform;
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                if (fallback == null) fallback = r;
                var label = Read(c, "name") as Text;
                if (!string.IsNullOrEmpty(name) && (string.Equals((string)Read(c, "nameHead"), name, StringComparison.Ordinal)
                    || (label != null && label.text.Contains(name)))) return r;
            }
            return fallback;
        }
        private static Texture2D Clouds()
        {
            if (cloudTexture != null) return cloudTexture;
            using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream("DarkerThanDarkness.CrimsonClouds.png"))
            {
                if (stream == null) return null;
                var bytes = new byte[stream.Length];
                int pos = 0, n;
                while (pos < bytes.Length && (n = stream.Read(bytes, pos, bytes.Length - pos)) > 0) pos += n;
                cloudTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(cloudTexture, bytes)) return null;
                cloudTexture.wrapMode = TextureWrapMode.Repeat;
                cloudTexture.filterMode = FilterMode.Bilinear;
                return cloudTexture;
            }
        }
        private void UpdateBackground(bool active)
        {
            if (!active)
            {
                if (backgroundLayer != null) backgroundLayer.gameObject.SetActive(false);
                return;
            }
            var backdrop = Read(visualUI, "backdrop");
            if (backdrop == null) return;
            var front = Read(backdrop, "front") as RawImage;
            var back = Read(backdrop, "back") as RawImage;
            if (front == null || front.texture == null || !front.gameObject.activeInHierarchy || front.color.a < .01f) front = back;
            bool flow = string.Equals(backgroundMode.Value, "Flow", StringComparison.OrdinalIgnoreCase);
            if (front == null || (!flow && front.texture == null)) return;
            var tex = flow ? Clouds() : front.texture;
            if (tex == null) return;
            if (backgroundLayer == null)
            {
                var go = new GameObject("Darker background", typeof(RectTransform), typeof(RawImage));
                backgroundLayer = go.GetComponent<RawImage>();
                backgroundLayer.raycastTarget = false;
            }
            var r = backgroundLayer.rectTransform;
            var f = front.rectTransform;
            if (r.parent != f.parent) r.SetParent(f.parent, false);
            r.anchorMin = f.anchorMin; r.anchorMax = f.anchorMax;
            r.pivot = new Vector2(.5f, .5f);
            r.anchoredPosition = f.anchoredPosition;
            r.sizeDelta = f.sizeDelta;
            if (r.GetSiblingIndex() != f.GetSiblingIndex() + 1) r.SetSiblingIndex(f.GetSiblingIndex() + 1);
            float t = Time.unscaledTime;
            float angle = flow ? -7f : t * 4.3f;
            r.localRotation = Quaternion.Euler(0, 0, angle);
            float a = angle * Mathf.Deg2Rad, w = Mathf.Max(1, f.rect.width), h = Mathf.Max(1, f.rect.height);
            float c = Mathf.Abs(Mathf.Cos(a)), s = Mathf.Abs(Mathf.Sin(a));
            float cover = 1.02f * Mathf.Max(c + h / w * s, c + w / h * s);
            r.localScale = Vector3.one * cover;
            backgroundLayer.texture = tex;
            backgroundLayer.uvRect = flow ? new Rect(t * .018f, t * .004f, 1.2f, 1.2f) : front.uvRect;
            backgroundLayer.color = flow ? Color.white : new Color(.78f, .76f, .78f, 1);
            backgroundLayer.gameObject.SetActive(true);
            if (flow && flowLayer == null)
            {
                var go = new GameObject("Crimson cloud detail", typeof(RectTransform), typeof(RawImage));
                flowLayer = go.GetComponent<RawImage>();
                flowLayer.rectTransform.SetParent(r, false);
                flowLayer.raycastTarget = false;
            }
            if (flowLayer != null)
            {
                flowLayer.gameObject.SetActive(flow);
                if (flow)
                {
                    var detail = flowLayer.rectTransform;
                    detail.anchorMin = Vector2.zero; detail.anchorMax = Vector2.one;
                    detail.offsetMin = Vector2.zero; detail.offsetMax = Vector2.zero;
                    detail.localScale = Vector3.one * 1.15f;
                    detail.localRotation = Quaternion.Euler(0, 0, 3f * Mathf.Sin(t * .22f));
                    flowLayer.texture = tex;
                    flowLayer.uvRect = new Rect(-t * .011f, t * .006f, .85f, 1.1f);
                    flowLayer.color = new Color(1, 1, 1, .23f);
                }
            }
        }
        private static Sprite VisualShape(int kind)
        {
            var existing = kind == 0 ? softRing : kind == 1 ? smokePuff : meteorGlow;
            if (existing != null) return existing;
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x - 127.5f) / 127.5f, v = (y - 127.5f) / 127.5f;
                    float d = Mathf.Sqrt(u * u + v * v), angle = Mathf.Atan2(v, u), alpha;
                    if (kind == 0)
                    {
                        float ring = .78f + .025f * Mathf.Sin(7 * angle) + .014f * Mathf.Sin(15 * angle);
                        alpha = Mathf.Exp(-Mathf.Abs(d - ring) * 48f) + .28f * Mathf.Exp(-Mathf.Abs(d - ring) * 13f);
                    }
                    else if (kind == 1)
                    {
                        float noise = .13f * Mathf.Sin(u * 17 + v * 9) * Mathf.Cos(v * 13 - u * 5)
                            + .08f * Mathf.Sin(v * 27 + u * 19);
                        alpha = Mathf.Clamp01((1f - d + noise) * 1.7f) * Mathf.Clamp01(1f - d);
                    }
                    else alpha = Mathf.Pow(Mathf.Clamp01(1f - d), 2.5f);
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255));
                }
            tex.SetPixels32(pixels); tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f));
            if (kind == 0) softRing = sprite; else if (kind == 1) smokePuff = sprite; else meteorGlow = sprite;
            return sprite;
        }
        private static Image Piece(string name, int shape)
        {
            EnsureVisualCanvas();
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var r = (RectTransform)go.transform;
            r.SetParent(visualRoot, false);
            r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
            var image = go.GetComponent<Image>();
            image.sprite = VisualShape(shape);
            image.raycastTarget = false;
            return image;
        }
        private static void Place(Image image, Vector2 screen, Vector2 size, Color color, float angle = 0)
        {
            var r = image.rectTransform;
            r.anchoredPosition = screen - new Vector2(Screen.width * .5f, Screen.height * .5f);
            r.sizeDelta = size; r.localRotation = Quaternion.Euler(0, 0, angle); image.color = color;
        }
        private static Vector2 BossPoint()
        {
            return hitCard != null ? ScreenPoint(hitCard) : new Vector2(Screen.width * .08f, Screen.height * .86f);
        }
        private static float Reach(Vector2 p)
        {
            return Mathf.Max(Vector2.Distance(p, Vector2.zero), Vector2.Distance(p, new Vector2(Screen.width, 0)),
                Vector2.Distance(p, new Vector2(0, Screen.height)), Vector2.Distance(p, new Vector2(Screen.width, Screen.height)));
        }
        private static readonly Dictionary<RectTransform, Vector3> ShakeApplied = new Dictionary<RectTransform, Vector3>();
        private static void RestoreShake()
        {
            foreach (var p in ShakeOriginals)
                if (p.Key != null && ShakeApplied.ContainsKey(p.Key) &&
                    (p.Key.localPosition - ShakeApplied[p.Key]).sqrMagnitude < .01f)
                    p.Key.localPosition = p.Value;
            ShakeOriginals.Clear(); ShakeApplied.Clear();
        }
        private static void Shake(RectTransform r, float amount, float t)
        {
            if (r == null || !r.gameObject.activeInHierarchy || ShakeOriginals.ContainsKey(r)) return;
            var pos = r.localPosition;
            ShakeOriginals[r] = pos;
            r.localPosition = pos + new Vector3(Mathf.Sin(t * 143f) * amount, Mathf.Cos(t * 117f) * amount * .65f, 0);
            ShakeApplied[r] = r.localPosition;
        }
        private void VisualTick()
        {
            if (warpedRoot != null)
            {
                warpedRoot.localRotation = warpRotation;
                warpedRoot.localScale = warpScale;
                warpedRoot = null;
            }
            RestoreShake();
            if (visualFailed || visualUI == null) return;
            try
            {
                var gameRoot = Read(visualUI, "gameRoot") as GameObject;
                if (gameRoot == null || !gameRoot.activeInHierarchy)
                {
                    UpdateBackground(false);
                    foreach (var list in SmokeLayers.Values)
                        foreach (var img in list) if (img != null) img.gameObject.SetActive(false);
                    if (flashLayer != null) flashLayer.gameObject.SetActive(false);
                    if (blurLayer != null) blurLayer.gameObject.SetActive(false);
                    return;
                }
                bool bossVisible = hitCard != null && hitCard.gameObject.activeInHierarchy;
                UpdateBackground(bossVisible);
                if (bossVisible)
                {
                    try
                    {
                        if (Input.GetKeyDown(KeyCode.F10))
                            backgroundMode.Value = string.Equals(backgroundMode.Value, "Flow", StringComparison.OrdinalIgnoreCase) ? "Torii" : "Flow";
                    }
                    catch (InvalidOperationException) { }
                }
                UpdateSmoke();
                if (blurLayer != null)
                {
                    float p = Mathf.Clamp01((Time.unscaledTime - blurStart) / .28f);
                    blurLayer.gameObject.SetActive(p < 1);
                    blurLayer.color = new Color(1, 1, 1, .32f * visualStrength.Value * (1 - p));
                }
            }
            catch (Exception e)
            {
                visualFailed = true;
                Logger.LogWarning("DTD visual effects disabled: " + e);
            }
        }
        private void LateUpdate()
        {
            if (visualFailed || visualUI == null) return;
            float t = Time.unscaledTime, strength = visualStrength.Value;
            float hitAge = t - cardHit;
            if (hitCard != null && hitAge < .22f)
                Shake(hitCard, 15f * strength * Mathf.Pow(1f - hitAge / .22f, 2), t);
            if (waveRoot != null && waveKind == 2 && t - waveStart < 1.1f)
            {
                float pulse = Mathf.Abs(Mathf.Sin((t - waveStart) * 25f));
                Shake(waveRoot, 5f * strength * pulse * (1f - (t - waveStart) / 1.1f), t);
            }
            if (waveRoot != null && waveKind == 1 && t - waveStart < 2.1f)
            {
                float p = Mathf.Clamp01((t - waveStart) / 2.1f);
                float envelope = Mathf.Sin(p * Mathf.PI) * strength;
                warpedRoot = waveRoot;
                warpRotation = warpedRoot.localRotation; warpScale = warpedRoot.localScale;
                warpedRoot.localRotation = warpRotation * Quaternion.Euler(0, 0, Mathf.Sin(p * 9f) * .45f * envelope);
                warpedRoot.localScale = warpScale * (1f + .009f * envelope);
            }
            foreach (var p in PlayerHits.ToArray())
            {
                float age = t - p.Value;
                if (p.Key == null || age > .18f) { PlayerHits.Remove(p.Key); continue; }
                Shake(p.Key, 12f * strength * (1f - age / .18f), t);
            }
        }
        private static void UpdateSmoke()
        {
            var players = visualSnapshot == null ? null : Read(visualSnapshot, "players") as IList;
            var cards = Read(visualUI, "partyCards") as IList;
            var wanted = new HashSet<long>();
            if (players != null && cards != null)
                foreach (var p in players)
                {
                    var traits = Read(p, "traits") as IList;
                    if (traits == null || !traits.Contains(CurseId)) continue;
                    long id = (long)Read(p, "id");
                    foreach (var card in cards)
                    {
                        if ((long)Read(card, "playerId") != id) continue;
                        var r = Read(card, "root") as RectTransform;
                        if (r == null || !r.gameObject.activeInHierarchy) continue;
                        wanted.Add(id);
                        List<RawImage> list;
                        if (!SmokeLayers.TryGetValue(id, out list))
                        {
                            list = new List<RawImage>();
                            for (int i = 0; i < 12; i++)
                            {
                                var raw = RawLayer("Black smoke");
                                raw.texture = VisualShape(1).texture; list.Add(raw);
                            }
                            SmokeLayers.Add(id, list);
                        }
                        Vector2 center = ScreenPoint(r);
                        var corners = new Vector3[4]; r.GetWorldCorners(corners);
                        float width = Vector2.Distance(RectTransformUtility.WorldToScreenPoint(null, corners[0]),
                            RectTransformUtility.WorldToScreenPoint(null, corners[3]));
                        float height = Vector2.Distance(RectTransformUtility.WorldToScreenPoint(null, corners[0]),
                            RectTransformUtility.WorldToScreenPoint(null, corners[1]));
                        for (int i = 0; i < list.Count; i++)
                        {
                            var img = list[i]; img.gameObject.SetActive(true);
                            float phase = (Time.unscaledTime * .22f + i * .173f) % 1f;
                            float x = center.x + (i / 11f - .5f) * width + Mathf.Sin(i * 7 + phase * 4) * height * .18f;
                            float y = center.y - height * .45f + phase * height * 1.4f;
                            var rt = img.rectTransform;
                            rt.anchorMin = rt.anchorMax = new Vector2(.5f, .5f);
                            rt.anchoredPosition = new Vector2(x - Screen.width * .5f, y - Screen.height * .5f);
                            float size = height * (.24f + phase * .6f);
                            rt.sizeDelta = new Vector2(size * 1.3f, size);
                            rt.localRotation = Quaternion.Euler(0, 0, i * 37 + phase * 45);
                            img.color = new Color(.025f, .008f, .035f, Mathf.Sin(phase * Mathf.PI) * .72f);
                        }
                    }
                }
            foreach (var p in SmokeLayers)
                if (!wanted.Contains(p.Key))
                    foreach (var img in p.Value) if (img != null) img.gameObject.SetActive(false);
        }
        private IEnumerator CaptureHitFlash()
        {
            if (flashLayer != null) flashLayer.gameObject.SetActive(false);
            yield return new WaitForEndOfFrame();
            Texture2D full = null, small = null;
            RenderTexture rt = null, previous = RenderTexture.active;
            try
            {
                full = ScreenCapture.CaptureScreenshotAsTexture();
                if (full == null) yield break;
                int w = Mathf.Min(1280, Screen.width), h = Mathf.Max(1, Mathf.RoundToInt(w * Screen.height / (float)Screen.width));
                rt = RenderTexture.GetTemporary(w, h, 0);
                Graphics.Blit(full, rt);
                RenderTexture.active = rt;
                small = new Texture2D(w, h, TextureFormat.RGBA32, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                var pixels = small.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    float l = (p.r * .26f + p.g * .58f + p.b * .16f) / 255f;
                    byte red = (byte)Mathf.Clamp(255f * Mathf.Pow(1f - Mathf.Exp(-l * 5f), 1.25f) - 8f, 0, 255);
                    pixels[i] = new Color32(red, 0, (byte)(red * .065f), 255);
                }
                small.SetPixels32(pixels); small.Apply();
                if (flashLayer == null)
                {
                    flashLayer = RawLayer("Red black hit flash");
                    Stretch(flashLayer.rectTransform);
                }
                if (flashTexture != null) Destroy(flashTexture);
                flashTexture = small; small = null;
                flashLayer.texture = flashTexture;
                flashLayer.rectTransform.SetAsLastSibling();
                flashLayer.color = new Color(1, 1, 1, visualStrength.Value);
                flashLayer.gameObject.SetActive(true);
                flashStart = lastFlash = Time.unscaledTime;
                StartCoroutine(FadeHitFlash(flashLayer));
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (full != null) Destroy(full);
                if (small != null) Destroy(small);
                flashPending = false;
            }
        }
        private IEnumerator FadeHitFlash(RawImage layer)
        {
            try
            {
                while (layer != null && Time.unscaledTime - flashStart < .38f)
                {
                    float age = Time.unscaledTime - flashStart;
                    layer.color = new Color(1, 1, 1, visualStrength.Value * (1f - Mathf.Clamp01((age - .09f) / .29f)));
                    yield return null;
                }
            }
            finally { if (layer != null) layer.gameObject.SetActive(false); }
        }
        private IEnumerator CaptureBlurPulse()
        {
            yield return new WaitForEndOfFrame();
            Texture2D full = null, small = null;
            RenderTexture rt = null, previous = RenderTexture.active;
            try
            {
                full = ScreenCapture.CaptureScreenshotAsTexture();
                if (full == null) yield break;
                int w = Mathf.Max(1, Screen.width / 4), h = Mathf.Max(1, Screen.height / 4);
                rt = RenderTexture.GetTemporary(w, h, 0);
                Graphics.Blit(full, rt); RenderTexture.active = rt;
                small = new Texture2D(w, h, TextureFormat.RGBA32, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0); small.Apply();
                small.filterMode = FilterMode.Bilinear;
                if (blurLayer == null) { blurLayer = RawLayer("Brief shockwave blur"); Stretch(blurLayer.rectTransform); }
                if (blurTexture != null) Destroy(blurTexture);
                blurTexture = small; small = null;
                blurLayer.texture = blurTexture; blurLayer.rectTransform.SetAsFirstSibling();
                blurStart = Time.unscaledTime; blurLayer.gameObject.SetActive(true);
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (full != null) Destroy(full);
                if (small != null) Destroy(small);
            }
        }
        private static List<RectTransform> PartyRoots()
        {
            var result = new List<RectTransform>();
            if (visualUI == null) return result;
            var cards = Read(visualUI, "partyCards") as IList;
            if (cards != null)
                foreach (var card in cards)
                {
                    var r = Read(card, "root") as RectTransform;
                    if (r != null && r.gameObject.activeInHierarchy) result.Add(r);
                }
            return result;
        }
        private static void RemovePieces(List<Image> pieces)
        {
            foreach (var image in pieces) if (image != null) Destroy(image.gameObject);
        }
        private IEnumerator ShowVisualRitual(int kind, string targetName)
        {
            var pieces = new List<Image>();
            Vector2 origin = BossPoint();
            var target = PlayerCard(targetName);
            Vector2 destination = target != null ? ScreenPoint(target) : new Vector2(Screen.width * .82f, Screen.height * .86f);
            float start = Time.unscaledTime;
            try
            {
                if (kind == 0)
                {
                    var targets = PartyRoots();
                    foreach (var r in targets)
                        for (int j = 0; j < 22; j++) pieces.Add(Piece("Dark transmission", 1));
                    while (Time.unscaledTime - start < .9f)
                    {
                        float t = (Time.unscaledTime - start) / .9f;
                        for (int k = 0; k < targets.Count; k++)
                        {
                            var r = targets[k];
                            if (r == null) continue;
                            Vector2 end = ScreenPoint(r);
                            for (int j = 0; j < 22; j++)
                            {
                                float u = j / 21f, p = Mathf.Clamp01(t / .62f);
                                float v = Mathf.Min(u, p);
                                Vector2 pos = Vector2.Lerp(origin, end, v);
                                pos.y += Mathf.Sin(v * Mathf.PI) * (45f * Mathf.Sin(v * 23 + t * 14) + 40f * (k % 2 == 0 ? 1 : -1));
                                float size = u <= p ? 18f + 9f * Mathf.Sin(j * 2 + t * 10) : 0;
                                Place(pieces[k * 22 + j], pos, new Vector2(size * 1.7f, size),
                                    new Color(.035f, .008f, .045f, Mathf.Clamp01((1f - t) * 3)));
                            }
                            if (t > .62f && t < .68f) PlayerHits[r] = Time.unscaledTime;
                        }
                        yield return null;
                    }
                }
                else if (kind == 1 || kind == 2)
                {
                    if (kind == 2 && visualStrength.Value > 0) StartCoroutine(CaptureBlurPulse());
                    int count = kind == 2 ? 3 : 2;
                    for (int i = 0; i < count; i++) pieces.Add(Piece("Ritual wave", 0));
                    float duration = kind == 2 ? 1.1f : 2.1f;
                    waveStart = start; waveKind = kind;
                    waveRoot = visualUI == null ? null : Read(visualUI, "canvasRoot") as RectTransform;
                    while (Time.unscaledTime - start < duration)
                    {
                        float t = (Time.unscaledTime - start) / duration;
                        float reach = Reach(origin) * 1.35f;
                        for (int i = 0; i < count; i++)
                        {
                            float delay = i * (kind == 2 ? .16f : .19f);
                            float p = Mathf.Clamp01((t - delay) / (1f - delay));
                            float radius = 10 + reach * (kind == 2 ? 1 - Mathf.Pow(1 - Mathf.Clamp01(p / .77f), 1.35f) : p);
                            float alpha = Mathf.Clamp01(p * 18) * (1 - Mathf.Clamp01((p - .8f) / .2f));
                            float size = radius * 2 / .78f;
                            Place(pieces[i], origin, new Vector2(size, size * (kind == 1 ? 1 + .08f * Mathf.Sin(t * 7) : 1)),
                                new Color(.92f, .045f, .09f, alpha * .85f), kind == 1 ? t * 37 + i * 30 : i * 17);
                        }
                        yield return null;
                    }
                    if (waveStart == start) { waveKind = -1; waveRoot = null; }
                }
                else
                {
                    for (int i = 0; i < 100; i++) pieces.Add(Piece("Blood meteor", 2));
                    const float orbit = 1.05f, dash = .15f, impact = .26f, stagger = .17f;
                    var hitTimes = new bool[10];
                    while (Time.unscaledTime - start < 9 * stagger + orbit + dash + impact)
                    {
                        float t = Time.unscaledTime - start;
                        for (int i = 0; i < 10; i++)
                        {
                            float q = t - i * stagger;
                            float a = (i * 137.5f + 25) * Mathf.Deg2Rad;
                            Vector2 direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                            float reach = Mathf.Min(Screen.width, Screen.height) * (.18f + .07f * (i % 3));
                            Vector2 launch = destination + direction * reach;
                            Vector2 control = (origin + launch) * .5f + new Vector2(-direction.y, direction.x) * reach * (i % 2 == 0 ? 1 : -1);
                            for (int j = 0; j < 10; j++)
                            {
                                var image = pieces[i * 10 + j];
                                if (q < 0 || q > orbit + dash + impact)
                                { image.color = new Color(1, 0, 0, 0); continue; }
                                if (q >= orbit + dash)
                                {
                                    float f = Mathf.Clamp01((q - orbit - dash) / impact);
                                    float size = (20 + 90 * f) * Screen.height / 1080f;
                                    float spread = a + (j - 5) * .31f;
                                    Vector2 spark = new Vector2(Mathf.Cos(spread), Mathf.Sin(spread));
                                    Vector2 point = j == 0 ? destination : destination + spark * size * (.3f + .12f * j);
                                    Place(image, point, j == 0 ? new Vector2(size, size) : new Vector2(size * .42f, size * .065f),
                                        new Color(1, .05f, .09f, (1 - f) * .95f), spread * Mathf.Rad2Deg);
                                    if (!hitTimes[i] && target != null) { hitTimes[i] = true; PlayerHits[target] = Time.unscaledTime; }
                                    continue;
                                }
                                float v = Mathf.Max(0, q - j * .018f);
                                Vector2 pos, tangent;
                                if (v < orbit)
                                {
                                    float f = Mathf.SmoothStep(0, 1, v / orbit), u = 1 - f;
                                    pos = u * u * origin + 2 * u * f * control + f * f * launch;
                                    tangent = 2 * u * (control - origin) + 2 * f * (launch - control);
                                }
                                else
                                {
                                    float f = Mathf.Clamp01((v - orbit) / dash);
                                    pos = Vector2.Lerp(launch, destination, f * f * f);
                                    tangent = destination - launch;
                                }
                                float scale = Screen.height / 1080f;
                                float angle = Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg;
                                float length = (j == 0 ? 46 : 50 + j * 14) * scale;
                                float width = (j == 0 ? 54 : 32 - j * 2) * scale;
                                Place(image, pos, new Vector2(length, width),
                                    new Color(j % 3 == 2 ? .35f : 1f, j == 0 ? .17f : .025f, .055f, (1 - j * .085f) * .95f), angle);
                            }
                        }
                        yield return null;
                    }
                }
            }
            finally { RemovePieces(pieces); }
        }
        private void OnDestroy()
        {
            RestoreShake();
            if (visualCanvas != null) Destroy(visualCanvas);
            if (backgroundLayer != null) Destroy(backgroundLayer.gameObject);
            if (flashTexture != null) Destroy(flashTexture);
            if (blurTexture != null) Destroy(blurTexture);
            if (cloudTexture != null) Destroy(cloudTexture);
            SmokeLayers.Clear(); PlayerHits.Clear();
        }
    }
}
