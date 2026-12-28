using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class MaidenCopsLocal
{
    private static bool s_initialized;
    private static bool s_loggedRes;
    private static int s_recheckFrames;
    private static readonly Dictionary<int, Component> s_sortAddCache = new Dictionary<int, Component>(256);
    private static readonly Dictionary<string, byte[]> s_pbkdf2Cache = new Dictionary<string, byte[]>(8);
    private static byte[] s_sessionSalt;
    private static int s_dpadLogged;

    private sealed class Watcher : MonoBehaviour
    {
        private void LateUpdate()
        {
            if (s_recheckFrames > 0)
            {
                s_recheckFrames--;
                if (s_recheckFrames == 0)
                {
                    int cams, fx, blur;
                    ApplyRenderTweaks(false, out cams, out fx, out blur);
                    if (fx > 0)
                        Log("Recheck(final): disabledFx=" + fx);
                }
            }
        }
    }

    private static bool LogsEnabled()
    {
        return Environment.GetEnvironmentVariable("UA_KEEP_LOGS") == "1";
    }

    private static void Log(string msg)
    {
        if (LogsEnabled())
            Debug.Log("[MaidenCopsLocal] " + msg);
    }

    public static void Initialize()
    {
        if (s_initialized) return;
        s_initialized = true;
        try
        {
            Debug.unityLogger.logEnabled = LogsEnabled();
            QualitySettings.antiAliasing = 0;
            QualitySettings.shadows = ShadowQuality.Disable;
            QualitySettings.shadowCascades = 0;
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
            QualitySettings.pixelLightCount = 0;
            QualitySettings.softParticles = false;
            QualitySettings.lodBias = 0.75f;
            QualitySettings.particleRaycastBudget = 16;
            QualitySettings.skinWeights = SkinWeights.OneBone;
            QualitySettings.asyncUploadTimeSlice = 4;
            QualitySettings.asyncUploadBufferSize = 8;
            Application.targetFrameRate = 60;
            Time.maximumDeltaTime = 0.05f;
            Time.fixedDeltaTime = 0.02f;
            Physics2D.velocityIterations = 4;
            Physics2D.positionIterations = 2;
            Physics2D.reuseCollisionCallbacks = true;
            Cursor.visible = false;
            EnsureSaveDir();
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.lowMemory += OnLowMemory;
            try
            {
                GameObject go = new GameObject("__MaidenCopsWatcher");
                go.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<Watcher>();
            }
            catch { }
            s_recheckFrames = 3;
            int ic, ifx, iblur;
            ApplyRenderTweaks(true, out ic, out ifx, out iblur);
            // Seed precomputed PBKDF2-SHA1(1000) key for default save salt (0 threads, <1 ms on very first GAME SAVED!)
            SeedDefaultSaveKey();
            string[] joys = Input.GetJoystickNames();
            Log("Initialized! Screen=" + Screen.width + "x" + Screen.height +
                " persistentDataPath=" + Application.persistentDataPath +
                " joysticks=" + (joys != null ? joys.Length : 0) +
                (joys != null && joys.Length > 0 ? " [" + string.Join(", ", joys) + "]" : ""));
        }
        catch (Exception ex)
        {
            Debug.LogError("[MaidenCopsLocal] Initialize error: " + ex);
        }
    }

    public static void EnsureSaveDir()
    {
        try
        {
            string p = Application.persistentDataPath;
            if (!string.IsNullOrEmpty(p) && !Directory.Exists(p))
                Directory.CreateDirectory(p);
        }
        catch { }
    }

    public static void SafeSetResolution(int width, int height, bool fullscreen)
    {
        if (!s_loggedRes)
        {
            s_loggedRes = true;
            Log("Skipped SetResolution(" + width + "x" + height + ", fs=" + fullscreen + ") keeping native " + Screen.width + "x" + Screen.height);
        }
    }

    public static void SafeSetVSync(int count)
    {
        QualitySettings.vSyncCount = 0;
    }

    public static bool ShouldSkipRenderer(Renderer r)
    {
        return r != null && !r.isVisible;
    }

    public static bool ShouldSkipSortOrder(Renderer r, Renderer p)
    {
        if (r != null && r.isVisible) return false;
        if (p != null && p.isVisible) return false;
        return r != null || p != null;
    }

    public static int FastSortOrderByPosition(List<Vector3> segment, float divisor, Vector3 position)
    {
        if (segment == null) return 0;
        int count = segment.Count;
        if (count <= 1 || divisor <= 0f) return 0;
        int maxIdx = count - 1;
        float topY = segment[0].y;
        float raw = (topY - position.y) / divisor;
        if (raw <= 0f) return 0;
        if (raw >= maxIdx) return maxIdx;
        int lo = (int)raw;
        int hi = lo + 1;
        if (hi > maxIdx) return lo;
        float dLo = Mathf.Abs(position.y - segment[lo].y);
        float dHi = Mathf.Abs(position.y - segment[hi].y);
        return dHi < dLo ? hi : lo;
    }

    public static T CachedGetSortAdd<T>(Component c) where T : Component
    {
        if (c == null) return null;
        int id = c.GetInstanceID();
        Component cached;
        if (s_sortAddCache.TryGetValue(id, out cached))
            return cached as T;
        T found = c.GetComponent<T>();
        s_sortAddCache[id] = found;
        return found;
    }

    public static void SetSortOrderIfChanged(Renderer r, int order)
    {
        if (r != null && r.sortingOrder != order)
            r.sortingOrder = order;
    }

    private static bool IsDecorativeAnimator(string n)
    {
        return n.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Fogo", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Smoke", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Spark", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Trash", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Lixo", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Porta", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Door", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Janela", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Prop", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Bueiro", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Luz", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
               n.IndexOf("Agua", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool KeepAlwaysAnimate(Transform tr)
    {
        while (tr != null)
        {
            string n = tr.name;
            if (n.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Priscilla", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Priscila", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Nina", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Meiga", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Canvas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("HUD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("GUI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Cutscene", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            tr = tr.parent;
        }
        return false;
    }

    private static void ApplyRenderTweaks(bool scanMaterials, out int camCount, out int disabledFx, out int disabledBlur)
    {
        camCount = 0;
        disabledFx = 0;
        disabledBlur = 0;
        bool allowPp = Environment.GetEnvironmentVariable("MC_PP") == "1";
        bool allowCrt = Environment.GetEnvironmentVariable("MC_CRT") == "1";
        bool allowBlur = Environment.GetEnvironmentVariable("MC_BLUR") == "1";

        Camera[] cams = UnityEngine.Object.FindObjectsOfType<Camera>(true);
        camCount = cams.Length;
        bool hasSolidClearMain = false;
        for (int i = 0; i < cams.Length; i++)
        {
            Camera cam = cams[i];
            if (cam == null) continue;
            if (cam.enabled && cam.cullingMask != 0 &&
                (cam.clearFlags == CameraClearFlags.SolidColor || cam.clearFlags == CameraClearFlags.Skybox) &&
                cam.gameObject.name.IndexOf("Effect Only", StringComparison.OrdinalIgnoreCase) < 0 &&
                cam.gameObject.name.IndexOf("Loading", StringComparison.OrdinalIgnoreCase) < 0)
            {
                hasSolidClearMain = true;
                break;
            }
        }
        for (int i = 0; i < cams.Length; i++)
        {
            Camera cam = cams[i];
            if (cam == null) continue;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            // When Bloom & CRT are disabled, "Pixel Perfect Camera Effect Only" does an entire redundant
            // UI-layer camera pass every frame for nothing. Disable it cleanly.
            if (!allowPp && !allowCrt && cam.enabled &&
                cam.gameObject.name.IndexOf("Effect Only", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cam.enabled = false;
                disabledFx++;
            }
            // "Camera View Back" (cullingMask == 0) only paints letterbox black behind the main camera.
            // Skip that redundant full-screen clear pass whenever the main camera already clears color.
            if (hasSolidClearMain && cam.enabled && cam.cullingMask == 0 &&
                cam.gameObject.name.IndexOf("View Back", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cam.enabled = false;
                disabledFx++;
            }
        }

        // Disable PixelPerfectCamera internal letterbox/pillarbox cropping so the host scaler
        // fills every console display without black bars.
        bool keepLetterbox = string.Equals(Environment.GetEnvironmentVariable("UA_ASPECT"), "16:9", StringComparison.OrdinalIgnoreCase);
        MonoBehaviour[] mbs = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true);
        for (int i = 0; i < mbs.Length; i++)
        {
            MonoBehaviour mb = mbs[i];
            if (mb == null) continue;
            string tn = mb.GetType().Name;
            if (!keepLetterbox && tn == "PixelPerfectCamera")
            {
                try
                {
                    Type pt = mb.GetType();
                    PropertyInfo px = pt.GetProperty("cropFrameX");
                    if (px != null && px.CanWrite && px.PropertyType == typeof(bool)) px.SetValue(mb, false, null);
                    PropertyInfo py = pt.GetProperty("cropFrameY");
                    if (py != null && py.CanWrite && py.PropertyType == typeof(bool)) py.SetValue(mb, false, null);
                }
                catch { }
            }
            if (!mb.enabled) continue;
            if (!allowPp && (tn == "PostProcessLayer" || tn == "PostProcessVolume"))
            {
                mb.enabled = false;
                disabledFx++;
            }
            else if (!allowCrt && (tn == "CRTPostEffecter" || tn == "CRTEffect"))
            {
                mb.enabled = false;
                disabledFx++;
            }
        }

        // AllIn1SpriteShader's BLUR_ON / MOTIONBLUR_ON / CHROMABERR_ON execute expensive multi-tap
        // loops per pixel on Mali-G31. Disable them cleanly while preserving hit flashes and outlines.
        if (scanMaterials && !allowBlur)
        {
            Material[] mats = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                if (m.IsKeywordEnabled("BLUR_ON"))
                {
                    m.DisableKeyword("BLUR_ON");
                    disabledBlur++;
                }
                if (m.IsKeywordEnabled("MOTIONBLUR_ON"))
                {
                    m.DisableKeyword("MOTIONBLUR_ON");
                    disabledBlur++;
                }
                if (m.IsKeywordEnabled("CHROMABERR_ON"))
                {
                    m.DisableKeyword("CHROMABERR_ON");
                    disabledBlur++;
                }
            }
        }
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        try
        {
            s_sortAddCache.Clear();
            QualitySettings.vSyncCount = 0;
            int camCount, disabledFx, disabledBlur;
            ApplyRenderTweaks(true, out camCount, out disabledFx, out disabledBlur);
            s_recheckFrames = 3;

            int culled = 0;
            int culledFull = 0;
            Animator[] anims = UnityEngine.Object.FindObjectsOfType<Animator>(true);
            for (int i = 0; i < anims.Length; i++)
            {
                Animator a = anims[i];
                if (a == null || a.cullingMode != AnimatorCullingMode.AlwaysAnimate) continue;
                if (a.GetComponentInChildren<Renderer>(true) == null) continue;
                if (IsDecorativeAnimator(a.gameObject.name))
                {
                    a.cullingMode = AnimatorCullingMode.CullCompletely;
                    culledFull++;
                    continue;
                }
                if (KeepAlwaysAnimate(a.transform)) continue;
                a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                culled++;
            }

            int cappedPs = 0;
            ParticleSystem[] pss = UnityEngine.Object.FindObjectsOfType<ParticleSystem>(true);
            for (int i = 0; i < pss.Length; i++)
            {
                ParticleSystem ps = pss[i];
                if (ps == null) continue;
                var main = ps.main;
                int limit = IsDecorativeAnimator(ps.gameObject.name) ? 20 : 28;
                if (main.maxParticles > limit)
                {
                    main.maxParticles = limit;
                    cappedPs++;
                }
            }

            if (LogsEnabled())
            {
                string camInfo = "";
                Camera[] cams = UnityEngine.Object.FindObjectsOfType<Camera>(true);
                for (int i = 0; i < cams.Length; i++)
                {
                    Camera c = cams[i];
                    if (c == null) continue;
                    camInfo += (i > 0 ? "; " : "") + c.gameObject.name + "(en=" + (c.enabled ? "1" : "0") + ",act=" + (c.gameObject.activeInHierarchy ? "1" : "0") + ",d=" + c.depth + ",m=0x" + c.cullingMask.ToString("x") + ")";
                }
                Log("SceneLoaded: " + scene.name + " cams=" + camCount + " disabledFx=" + disabledFx +
                    " disabledBlur=" + disabledBlur + " culledAnim=" + culled + " culledFull=" + culledFull +
                    " cappedPs=" + cappedPs + " screen=" + Screen.width + "x" + Screen.height);
                Log("Cameras: " + camInfo);
            }
            ReleaseReadableSpriteCopies();
            if (scene.buildIndex >= 4)
            {
                Resources.UnloadUnusedAssets();
                GC.Collect(0, GCCollectionMode.Optimized);
            }
        }
        catch { }
    }

    private static void ReleaseReadableSpriteCopies()
    {
        try
        {
            Texture2D[] texs = Resources.FindObjectsOfTypeAll<Texture2D>();
            int freed = 0;
            long bytes = 0;
            for (int i = 0; i < texs.Length; i++)
            {
                Texture2D t = texs[i];
                if (t == null || !t.isReadable) continue;
                if (t.format != TextureFormat.RGBA32 && t.format != TextureFormat.ARGB32 && t.format != TextureFormat.RGB24) continue;
                if (t.width < 64 && t.height < 64) continue;
                string nm = t.name;
                if (!string.IsNullOrEmpty(nm) &&
                    (nm.IndexOf("Atlas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     nm.IndexOf("Font", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     nm.IndexOf("Cursor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     nm.IndexOf("Render", StringComparison.OrdinalIgnoreCase) >= 0))
                    continue;
                try
                {
                    long sz = (long)t.width * t.height * 4L;
                    t.Apply(false, true);
                    bytes += sz;
                    freed++;
                }
                catch { }
            }
            if (freed > 0)
                Log("Released CPU shadow copies of " + freed + " readable RGBA32 sprites (~" + (bytes / (1024L * 1024L)) + " MiB RAM saved)");
        }
        catch { }
    }

    private static readonly byte[] s_defaultSalt = new byte[32] {
        0x4d, 0x61, 0x69, 0x64, 0x65, 0x6e, 0x43, 0x6f, 0x70, 0x73, 0x56, 0x32, 0x53, 0x61, 0x6c, 0x74,
        0x31, 0x39, 0x38, 0x37, 0x32, 0x30, 0x32, 0x36, 0x41, 0x52, 0x4b, 0x4f, 0x53, 0x52, 0x33, 0x36
    };
    private static readonly byte[] s_defaultKey = new byte[32] {
        0xae, 0x35, 0x6a, 0xac, 0x05, 0x78, 0x90, 0xec, 0xe4, 0x38, 0xf7, 0x9f, 0x02, 0x73, 0x01, 0xdf,
        0x92, 0x6f, 0x85, 0x97, 0x77, 0xdc, 0xe1, 0xd2, 0x77, 0xb1, 0x7f, 0xc2, 0x27, 0x55, 0xd3, 0xbe
    };

    private static void SeedDefaultSaveKey()
    {
        if (s_sessionSalt == null) s_sessionSalt = s_defaultSalt;
        string cacheKey = "GYSrjv2ST3m|" + Convert.ToBase64String(s_defaultSalt);
        lock (s_pbkdf2Cache)
        {
            if (!s_pbkdf2Cache.ContainsKey(cacheKey))
                s_pbkdf2Cache[cacheKey] = s_defaultKey;
        }
    }

    private static byte[] GetCachedDerivedKey(string passPhrase, byte[] salt)
    {
        SeedDefaultSaveKey();
        string cacheKey = (passPhrase ?? "") + "|" + Convert.ToBase64String(salt);
        lock (s_pbkdf2Cache)
        {
            byte[] cached;
            if (s_pbkdf2Cache.TryGetValue(cacheKey, out cached))
                return cached;
        }
        byte[] derived;
        using (var password = new Rfc2898DeriveBytes(passPhrase ?? "", salt, 1000))
            derived = password.GetBytes(32);
        lock (s_pbkdf2Cache)
        {
            if (s_pbkdf2Cache.Count > 16) s_pbkdf2Cache.Clear();
            s_pbkdf2Cache[cacheKey] = derived;
        }
        return derived;
    }

    private static byte[] Random32Bytes()
    {
        byte[] b = new byte[32];
        using (var rng = new RNGCryptoServiceProvider())
            rng.GetBytes(b);
        return b;
    }

    public static string FastEncrypt(string plainText, string passPhrase)
    {
        try
        {
            SeedDefaultSaveKey();
            byte[] salt = s_sessionSalt;
            byte[] iv = Random32Bytes();
            byte[] plainBytes = Encoding.UTF8.GetBytes(plainText ?? "");
            byte[] key = GetCachedDerivedKey(passPhrase, salt);
            using (var sym = new RijndaelManaged())
            {
                sym.BlockSize = 256;
                sym.Mode = CipherMode.CBC;
                sym.Padding = PaddingMode.PKCS7;
                using (var enc = sym.CreateEncryptor(key, iv))
                using (var ms = new MemoryStream())
                {
                    ms.Write(salt, 0, 32);
                    ms.Write(iv, 0, 32);
                    using (var cs = new CryptoStream(ms, enc, CryptoStreamMode.Write))
                    {
                        cs.Write(plainBytes, 0, plainBytes.Length);
                        cs.FlushFinalBlock();
                    }
                    return Convert.ToBase64String(ms.ToArray());
                }
            }
        }
        catch (Exception ex)
        {
            Log("FastEncrypt error: " + ex.Message);
            return "";
        }
    }

    public static string FastDecrypt(string cipherText, string passPhrase)
    {
        try
        {
            if (string.IsNullOrEmpty(cipherText)) return "";
            byte[] all = Convert.FromBase64String(cipherText);
            if (all.Length <= 64) return "";
            byte[] salt = new byte[32];
            byte[] iv = new byte[32];
            int ctLen = all.Length - 64;
            Buffer.BlockCopy(all, 0, salt, 0, 32);
            Buffer.BlockCopy(all, 32, iv, 0, 32);
            byte[] key = GetCachedDerivedKey(passPhrase, salt);
            using (var sym = new RijndaelManaged())
            {
                sym.BlockSize = 256;
                sym.Mode = CipherMode.CBC;
                sym.Padding = PaddingMode.PKCS7;
                using (var dec = sym.CreateDecryptor(key, iv))
                using (var ms = new MemoryStream(all, 64, ctLen))
                using (var cs = new CryptoStream(ms, dec, CryptoStreamMode.Read))
                {
                    byte[] plain = new byte[ctLen];
                    int read = 0;
                    int n;
                    while ((n = cs.Read(plain, read, plain.Length - read)) > 0)
                        read += n;
                    return Encoding.UTF8.GetString(plain, 0, read);
                }
            }
        }
        catch (Exception ex)
        {
            Log("FastDecrypt error: " + ex.Message);
            return "";
        }
    }

    public static void EnsureDpadMoveBindings(object actionsJoystick)
    {
        if (actionsJoystick == null) return;
        try
        {
            Type at = actionsJoystick.GetType();
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            // InControl.InputControlType: DPadUp=11, DPadDown=12, DPadLeft=13, DPadRight=14
            string[] names = { "_moveUp", "_moveDown", "_moveLeft", "_moveRight" };
            int[] codes = { 11, 12, 13, 14 };
            int added = 0;
            for (int i = 0; i < 4; i++)
            {
                FieldInfo fi = at.GetField(names[i], bf);
                if (fi == null) continue;
                object act = fi.GetValue(actionsJoystick);
                if (act == null) continue;
                Type paType = act.GetType();
                MethodInfo addDef = null;
                MethodInfo addBind = null;
                MethodInfo[] ms = paType.GetMethods(BindingFlags.Instance | BindingFlags.Public);
                Type ctrlEnumType = null;
                for (int m = 0; m < ms.Length; m++)
                {
                    ParameterInfo[] ps = ms[m].GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType.IsEnum && ps[0].ParameterType.Name == "InputControlType")
                    {
                        ctrlEnumType = ps[0].ParameterType;
                        if (ms[m].Name == "AddDefaultBinding") addDef = ms[m];
                    }
                    else if (ms[m].Name == "AddBinding" && ps.Length == 1 && ps[0].ParameterType.Name == "BindingSource")
                    {
                        addBind = ms[m];
                    }
                }
                if (ctrlEnumType == null) continue;
                object enumVal = Enum.ToObject(ctrlEnumType, codes[i]);
                if (addDef != null)
                {
                    addDef.Invoke(act, new object[] { enumVal });
                    added++;
                }
                if (addBind != null)
                {
                    Type dbsType = ctrlEnumType.Assembly.GetType("InControl.DeviceBindingSource");
                    if (dbsType != null)
                    {
                        object src = Activator.CreateInstance(dbsType, new object[] { enumVal });
                        if (src != null) addBind.Invoke(act, new object[] { src });
                    }
                }
            }
            if (added > 0 && s_dpadLogged < 2)
            {
                s_dpadLogged++;
                Log("Ensured DPadUp/Down/Left/Right movement bindings on ActionsJoystick (" + added + " directions)");
            }
        }
        catch (Exception ex)
        {
            Log("EnsureDpadMoveBindings note: " + ex.Message);
        }
    }

    private static void OnLowMemory()
    {
        try
        {
            Resources.UnloadUnusedAssets();
            GC.Collect(0, GCCollectionMode.Optimized);
        }
        catch { }
    }
}
