#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProductIconsGenerator
{
    private const string DataFolder = "Assets/_Project/Products/Data";
    private const string IconFolder = "Assets/_Project/Products/Icons";
    private const int IconSize = 512;
    private const float CameraFov = 28f;
    // Keep the preview camera isolated from the currently open game scene.
    private const int PreviewLayer = 31;

    [MenuItem("Tools/Supermarket/Generate All Product Icons")]
    public static void GenerateAll()
    {
        string[] guids = AssetDatabase.FindAssets("t:ProductData", new[] { DataFolder });
        var products = new List<ProductData>();

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(path);
            if (data != null)
                products.Add(data);
        }

        if (products.Count == 0)
        {
            Debug.LogWarning("[Product Icons] No ProductData assets found in " + DataFolder);
            return;
        }

        if (!EditorUtility.DisplayDialog(
                "Generate Product Icons",
                "Generate transparent 512x512 PNG icons for " + products.Count + " products? Existing generated icons will be overwritten.",
                "Generate All", "Cancel"))
            return;

        Directory.CreateDirectory(IconFolder);
        int generated = 0;
        int skipped = 0;
        var failures = new List<string>();

        try
        {
            for (int i = 0; i < products.Count; i++)
            {
                ProductData data = products[i];
                EditorUtility.DisplayProgressBar(
                    "Generating Product Icons",
                    data.productName + " (" + (i + 1) + "/" + products.Count + ")",
                    (float)i / products.Count);

                if (data.productPrefab == null)
                {
                    skipped++;
                    failures.Add(data.name + ": Product Prefab is not assigned.");
                    continue;
                }

                try
                {
                    if (GenerateOne(data))
                        generated++;
                    else
                    {
                        skipped++;
                        failures.Add(data.name + ": Could not render an icon.");
                    }
                }
                catch (Exception ex)
                {
                    skipped++;
                    failures.Add(data.name + ": " + ex.Message);
                    Debug.LogException(ex);
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        string summary = "[Product Icons] Generated: " + generated + ", skipped/failed: " + skipped + ".";
        if (failures.Count > 0)
            summary += "\n" + string.Join("\n", failures);

        Debug.Log(summary);
        EditorUtility.DisplayDialog("Product Icons Finished",
            "Generated: " + generated + "\nSkipped/failed: " + skipped +
            (failures.Count > 0 ? "\nSee the Console for details." : ""),
            "OK");
    }

    [MenuItem("Tools/Supermarket/Generate Selected Product Icon")]
    public static void GenerateSelected()
    {
        ProductData data = Selection.activeObject as ProductData;
        if (data == null)
        {
            Debug.LogWarning("[Product Icons] Select a ProductData asset first.");
            return;
        }

        if (data.productPrefab == null)
        {
            EditorUtility.DisplayDialog("Product Icon", "Assign the Product Prefab field first.", "OK");
            return;
        }

        Directory.CreateDirectory(IconFolder);
        if (GenerateOne(data))
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Product Icons] Generated icon for " + data.productName);
        }
    }

    private static bool GenerateOne(ProductData data)
    {
        string prefabPath = AssetDatabase.GetAssetPath(data.productPrefab);
        if (string.IsNullOrEmpty(prefabPath))
            return false;

        RenderTexture renderTexture = null;
        Texture2D texture = null;
        GameObject instance = null;

        try
        {
            // Load the actual prefab asset contents in Unity's isolated prefab scene.
            // This preserves the imported model hierarchy and the prefab's authored transforms.
            instance = PrefabUtility.LoadPrefabContents(prefabPath);
            if (instance == null)
                return false;

            Scene previewScene = instance.scene;
            SetLayerRecursively(instance, PreviewLayer);

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            Bounds bounds;
            if (!TryGetProductBounds(instance, renderers, out bounds))
                return false;

            GameObject cameraObject = new GameObject("ProductIconCamera");
            SceneManager.MoveGameObjectToScene(cameraObject, previewScene);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            camera.fieldOfView = CameraFov;
            camera.aspect = 1f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1000f;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            // The prefab is loaded in its own isolated preview scene, so render all its model layers.
            // Do not restrict this to PreviewLayer: imported GLB child renderers may retain their source layer.

            AddDirectionalLight(previewScene, "ProductIconKeyLight", new Vector3(45f, -35f, 0f), 1.35f);
            AddDirectionalLight(previewScene, "ProductIconFillLight", new Vector3(25f, 145f, 0f), 0.65f);

            Vector3 viewDirection = new Vector3(4f, 2.7f, 5f).normalized;
            float radius = Mathf.Max(bounds.extents.magnitude, 0.05f);
            // Fit the complete prefab bounds with extra breathing room so tall/wide products are never cropped.
            float distance = radius / Mathf.Sin(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            distance *= 1.35f;
            camera.nearClipPlane = Mathf.Max(0.001f, distance - radius * 2.5f);
            camera.farClipPlane = distance + radius * 3f;

            camera.transform.position = bounds.center + viewDirection * distance;
            camera.transform.LookAt(bounds.center);
            camera.orthographic = false;

            renderTexture = new RenderTexture(IconSize, IconSize, 24, RenderTextureFormat.ARGB32);
            renderTexture.antiAliasing = 4;
            renderTexture.Create();
            camera.targetTexture = renderTexture;
            camera.Render();

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = renderTexture;
            texture = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false, false);
            texture.ReadPixels(new Rect(0, 0, IconSize, IconSize), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;

            // Do not report success for a blank/transparent render. This catches camera/prefab visibility issues.
            int visiblePixels = 0;
            Color32[] pixels = texture.GetPixels32();
            for (int p = 0; p < pixels.Length; p++)
                if (pixels[p].a > 8) visiblePixels++;

            if (visiblePixels < 100)
            {
                Debug.LogError("[Product Icons] Camera rendered no visible product pixels for " + data.name +
                    ". Renderer count: " + renderers.Length + ", bounds: " + bounds +
                    ". Check the imported GLB model hierarchy/materials.");
                return false;
            }

            string safeName = MakeSafeFileName(string.IsNullOrWhiteSpace(data.productId) ? data.name : data.productId);
            string assetPath = IconFolder + "/" + safeName + ".png";
            File.WriteAllBytes(assetPath, texture.EncodeToPNG());

            UnityEngine.Object.DestroyImmediate(texture);
            texture = null;

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = IconSize;
                importer.SaveAndReimport();
            }

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sprite == null)
                return false;

            SerializedObject serializedData = new SerializedObject(data);
            serializedData.FindProperty("productIcon").objectReferenceValue = sprite;
            serializedData.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            return true;
        }
        finally
        {
            if (texture != null)
                UnityEngine.Object.DestroyImmediate(texture);

            if (renderTexture != null)
            {
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }

            if (instance != null)
                PrefabUtility.UnloadPrefabContents(instance);
        }
    }

    private static void SetLayerRecursively(GameObject root, int layer)
    {
        root.layer = layer;
        foreach (Transform child in root.transform)
            SetLayerRecursively(child.gameObject, layer);
    }

    private static bool TryGetProductBounds(GameObject prefabRoot, Renderer[] renderers, out Bounds bounds)
    {
        bounds = new Bounds(Vector3.zero, Vector3.zero);
        bool found = false;

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;

            // Ignore renderers that are not part of the prefab's visible product model.
            if (renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer)
                continue;

            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return found;
    }

    private static void AddDirectionalLight(Scene scene, string objectName, Vector3 rotation, float intensity)
    {
        GameObject lightObject = new GameObject(objectName);
        SceneManager.MoveGameObjectToScene(lightObject, scene);
        lightObject.transform.rotation = Quaternion.Euler(rotation);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = Color.white;
        light.shadows = LightShadows.None;
    }

    private static string MakeSafeFileName(string value)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
            value = value.Replace(invalid.ToString(), "_");

        return value.Trim().Replace(" ", "_");
    }
}
#endif
