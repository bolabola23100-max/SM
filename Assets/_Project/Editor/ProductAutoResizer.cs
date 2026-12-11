using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Uniformly scales every prefab in a selected folder so its renderer bounds
/// fit inside a target box, while preserving the model's proportions.
/// </summary>
public class ProductAutoResizer : EditorWindow
{
    private DefaultAsset prefabFolder;
    private Vector3 targetSize = new Vector3(0.18f, 0.30f, 0.15f);
    private bool includeInactive = true;
    private bool previewReady;
    private readonly List<ResizeInfo> preview = new List<ResizeInfo>();

    private struct ResizeInfo
    {
        public string path;
        public Vector3 originalSize;
        public float factor;
        public bool valid;
    }

    [MenuItem("Tools/Supermarket/Auto Resize Products")]
    private static void OpenWindow()
    {
        GetWindow<ProductAutoResizer>("Product Auto Resizer");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Product Auto Resizer", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Scales each prefab uniformly so its visible Renderer bounds fit inside the target box. " +
            "Original proportions are preserved. The prefab assets themselves will be modified.",
            MessageType.Info);

        prefabFolder = (DefaultAsset)EditorGUILayout.ObjectField(
            "Prefab Folder", prefabFolder, typeof(DefaultAsset), false);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Maximum product size (Unity units)", EditorStyles.boldLabel);
        targetSize = EditorGUILayout.Vector3Field("Width / Height / Depth", targetSize);
        includeInactive = EditorGUILayout.Toggle("Include inactive objects", includeInactive);

        if (targetSize.x <= 0f || targetSize.y <= 0f || targetSize.z <= 0f)
            EditorGUILayout.HelpBox("All target dimensions must be greater than zero.", MessageType.Error);

        EditorGUILayout.Space(8);
        using (new EditorGUI.DisabledScope(!CanRun()))
        {
            if (GUILayout.Button("1. Preview Sizes", GUILayout.Height(30)))
                BuildPreview();

            using (new EditorGUI.DisabledScope(!previewReady || preview.Count == 0))
            {
                EditorGUILayout.HelpBox(
                    "2. Apply will permanently update the selected prefab files. " +
                    "Commit or back up your project before applying.",
                    MessageType.Warning);
                if (GUILayout.Button("2. Apply Resize To All Prefabs", GUILayout.Height(34)))
                    ApplyResize();
            }
        }

        if (previewReady)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Prefabs found: " + preview.Count);
            int validCount = 0;
            foreach (ResizeInfo item in preview)
                if (item.valid) validCount++;

            EditorGUILayout.LabelField("Can be resized: " + validCount);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                int shown = Mathf.Min(preview.Count, 12);
                for (int i = 0; i < shown; i++)
                {
                    ResizeInfo item = preview[i];
                    string name = Path.GetFileNameWithoutExtension(item.path);
                    string details = item.valid
                        ? string.Format(" {0:F3} × {1:F3} × {2:F3}  | Scale ×{3:F3}",
                            item.originalSize.x, item.originalSize.y, item.originalSize.z, item.factor)
                        : " (No usable Renderer bounds)";
                    EditorGUILayout.LabelField(name + details);
                }
                if (preview.Count > shown)
                    EditorGUILayout.LabelField("... and " + (preview.Count - shown) + " more.");
            }
        }
    }

    private bool CanRun()
    {
        if (prefabFolder == null || targetSize.x <= 0f || targetSize.y <= 0f || targetSize.z <= 0f)
            return false;

        string path = AssetDatabase.GetAssetPath(prefabFolder);
        return AssetDatabase.IsValidFolder(path) && path.StartsWith("Assets/", StringComparison.Ordinal);
    }

    private void BuildPreview()
    {
        preview.Clear();
        previewReady = false;

        string folder = AssetDatabase.GetAssetPath(prefabFolder);
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });

        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                EditorUtility.DisplayProgressBar("Scanning product prefabs",
                    Path.GetFileName(path), (float)i / Mathf.Max(1, guids.Length));

                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    Bounds bounds;
                    bool valid = TryGetBounds(root, out bounds);
                    ResizeInfo info = new ResizeInfo
                    {
                        path = path,
                        originalSize = valid ? bounds.size : Vector3.zero,
                        factor = valid ? CalculateFactor(bounds.size) : 1f,
                        valid = valid
                    };
                    preview.Add(info);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Could not inspect prefab " + path + ": " + ex.Message);
                    preview.Add(new ResizeInfo { path = path, valid = false });
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        previewReady = true;
        Repaint();
    }

    private void ApplyResize()
    {
        if (!previewReady || preview.Count == 0) return;

        if (!EditorUtility.DisplayDialog("Confirm Product Resize",
            "This will change " + preview.Count + " prefab assets in the selected folder. " +
            "The scale is uniform, so product proportions stay the same. Continue?",
            "Apply", "Cancel"))
            return;

        int changed = 0;
        int skipped = 0;

        try
        {
            for (int i = 0; i < preview.Count; i++)
            {
                ResizeInfo info = preview[i];
                EditorUtility.DisplayProgressBar("Resizing product prefabs",
                    Path.GetFileName(info.path), (float)i / Mathf.Max(1, preview.Count));

                if (!info.valid || Mathf.Abs(info.factor - 1f) < 0.0001f)
                {
                    skipped++;
                    continue;
                }

                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(info.path);
                    Bounds bounds;
                    if (!TryGetBounds(root, out bounds))
                    {
                        skipped++;
                        continue;
                    }

                    // Recalculate from current bounds, in case a prefab changed after preview.
                    float factor = CalculateFactor(bounds.size);
                    if (Mathf.Abs(factor - 1f) < 0.0001f)
                    {
                        skipped++;
                        continue;
                    }

                    root.transform.localScale *= factor;
                    PrefabUtility.SaveAsPrefabAsset(root, info.path);
                    changed++;
                }
                catch (Exception ex)
                {
                    Debug.LogError("Failed to resize prefab " + info.path + ": " + ex);
                    skipped++;
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        previewReady = false;
        preview.Clear();

        EditorUtility.DisplayDialog("Resize Complete",
            "Prefabs resized: " + changed + "\nSkipped: " + skipped +
            "\n\nCheck the products in the Scene before running the game.", "OK");
    }

    private float CalculateFactor(Vector3 size)
    {
        float x = targetSize.x / Mathf.Max(size.x, 0.0001f);
        float y = targetSize.y / Mathf.Max(size.y, 0.0001f);
        float z = targetSize.z / Mathf.Max(size.z, 0.0001f);
        return Mathf.Min(x, Mathf.Min(y, z));
    }

    private bool TryGetBounds(GameObject root, out Bounds bounds)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive);
        bool found = false;
        bounds = new Bounds(root.transform.position, Vector3.zero);

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled) continue;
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

        return found && bounds.size.sqrMagnitude > 0.000001f;
    }
}
