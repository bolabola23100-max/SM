using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Cleans ProductData assets whose prefab reference is missing and fits
/// a root BoxCollider to the visible Renderer bounds of product prefabs.
/// </summary>
public class ProductMaintenanceTools : EditorWindow
{
    private DefaultAsset productDataFolder;
    private DefaultAsset prefabFolder;
    private bool includeInactive = true;
    private bool previewReady;
    private readonly List<string> orphanDataPaths = new List<string>();
    private readonly List<string> prefabPaths = new List<string>();
    private Vector2 scroll;

    private const string DefaultDataFolder = "Assets/_Project/Products/Data";

    [MenuItem("Tools/Supermarket/Product Maintenance Tools")]
    private static void Open()
    {
        GetWindow<ProductMaintenanceTools>("Product Maintenance");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Product Maintenance", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "1) Find ProductData assets with missing/deleted prefab references, remove them from ProductDatabase, then delete the orphan assets. " +
            "2) Fit a BoxCollider to the visible model bounds of every prefab in a selected folder.",
            MessageType.Info);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("A. Remove ProductData With Missing Prefabs", EditorStyles.boldLabel);
        productDataFolder = (DefaultAsset)EditorGUILayout.ObjectField(
            "Product Data Folder", productDataFolder, typeof(DefaultAsset), false);
        if (productDataFolder == null)
            EditorGUILayout.LabelField("Default: " + DefaultDataFolder, EditorStyles.miniLabel);

        if (GUILayout.Button("1. Scan Missing Product Prefabs"))
            ScanOrphanData();

        if (orphanDataPaths.Count > 0)
        {
            EditorGUILayout.HelpBox("ProductData assets with empty prefab references: " + orphanDataPaths.Count, MessageType.Warning);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(150));
            foreach (string path in orphanDataPaths)
                EditorGUILayout.LabelField(path, EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("2. Remove From Database + Delete These Data Assets", GUILayout.Height(32)))
                DeleteOrphanData();
        }
        else if (previewReady)
        {
            EditorGUILayout.HelpBox("No orphan ProductData assets found.", MessageType.Info);
        }

        EditorGUILayout.Space(12);
        EditorGUILayout.LabelField("B. Fit BoxCollider To Product Model", EditorStyles.boldLabel);
        prefabFolder = (DefaultAsset)EditorGUILayout.ObjectField("Prefab Folder", prefabFolder, typeof(DefaultAsset), false);
        includeInactive = EditorGUILayout.Toggle("Include Inactive Renderers", includeInactive);

        using (new EditorGUI.DisabledScope(prefabFolder == null))
        {
            if (GUILayout.Button("Scan Prefabs"))
                ScanPrefabs();

            if (prefabPaths.Count > 0)
            {
                EditorGUILayout.HelpBox("Prefabs ready to process: " + prefabPaths.Count +
                    ". A BoxCollider will be added to the prefab root or updated if one already exists.", MessageType.Info);
                if (GUILayout.Button("Fit / Update BoxCollider On All Prefabs", GUILayout.Height(32)))
                    FitAllColliders();
            }
        }
    }

    private void ScanOrphanData()
    {
        orphanDataPaths.Clear();
        previewReady = false;

        string folder = productDataFolder != null
            ? AssetDatabase.GetAssetPath(productDataFolder)
            : DefaultDataFolder;

        if (!AssetDatabase.IsValidFolder(folder))
        {
            EditorUtility.DisplayDialog("Folder Not Found", "ProductData folder not found: " + folder, "OK");
            return;
        }

        string[] guids = AssetDatabase.FindAssets("t:ProductData", new[] { folder });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(path);
            if (data != null && data.productPrefab == null)
                orphanDataPaths.Add(path);
        }

        orphanDataPaths.Sort(StringComparer.OrdinalIgnoreCase);
        previewReady = true;
    }

    private void DeleteOrphanData()
    {
        if (orphanDataPaths.Count == 0) return;

        if (!EditorUtility.DisplayDialog("Confirm Product Data Cleanup",
            "This will remove " + orphanDataPaths.Count +
            " ProductData assets with missing prefab references from ProductDatabase and delete their .asset files. Continue?",
            "Delete Orphans", "Cancel"))
            return;

        ProductDatabase database = FindDatabase();
        int removedFromDatabase = 0;
        if (database != null)
        {
            SerializedObject so = new SerializedObject(database);
            SerializedProperty products = so.FindProperty("products");
            if (products != null && products.isArray)
            {
                HashSet<ProductData> orphanObjects = new HashSet<ProductData>();
                foreach (string path in orphanDataPaths)
                {
                    ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(path);
                    if (data != null) orphanObjects.Add(data);
                }

                for (int i = products.arraySize - 1; i >= 0; i--)
                {
                    ProductData entry = products.GetArrayElementAtIndex(i).objectReferenceValue as ProductData;
                    if (entry == null || orphanObjects.Contains(entry))
                    {
                        products.DeleteArrayElementAtIndex(i);
                        if (i < products.arraySize &&
                            products.GetArrayElementAtIndex(i).objectReferenceValue == entry)
                            products.DeleteArrayElementAtIndex(i);
                        removedFromDatabase++;
                    }
                }
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(database);
            }
        }
        else
        {
            Debug.LogWarning("[ProductMaintenance] ProductDatabase asset was not found. Orphan data assets will still be deleted.");
        }

        int deleted = 0;
        foreach (string path in orphanDataPaths)
            if (AssetDatabase.DeleteAsset(path)) deleted++;

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        orphanDataPaths.Clear();
        previewReady = false;

        EditorUtility.DisplayDialog("Cleanup Complete",
            "Deleted ProductData assets: " + deleted +
            "\nRemoved database entries: " + removedFromDatabase, "OK");
    }

    private void ScanPrefabs()
    {
        prefabPaths.Clear();
        if (prefabFolder == null) return;

        string folder = AssetDatabase.GetAssetPath(prefabFolder);
        if (!AssetDatabase.IsValidFolder(folder) || !folder.StartsWith("Assets/", StringComparison.Ordinal))
        {
            EditorUtility.DisplayDialog("Invalid Folder", "Select a folder inside Assets.", "OK");
            return;
        }

        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
        foreach (string guid in guids)
            prefabPaths.Add(AssetDatabase.GUIDToAssetPath(guid));

        prefabPaths.Sort(StringComparer.OrdinalIgnoreCase);
    }

    private void FitAllColliders()
    {
        if (prefabPaths.Count == 0) return;
        if (!EditorUtility.DisplayDialog("Confirm BoxCollider Fit",
            "Update the root BoxCollider on " + prefabPaths.Count +
            " prefabs using all enabled Renderer bounds? Existing root BoxCollider dimensions will be replaced.",
            "Apply", "Cancel"))
            return;

        int changed = 0;
        int skipped = 0;
        try
        {
            for (int i = 0; i < prefabPaths.Count; i++)
            {
                string path = prefabPaths[i];
                EditorUtility.DisplayProgressBar("Fitting Product BoxColliders",
                    Path.GetFileName(path), (float)i / Mathf.Max(1, prefabPaths.Count));

                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    if (!TryGetRootLocalBounds(root, out Bounds bounds))
                    {
                        skipped++;
                        continue;
                    }

                    BoxCollider box = root.GetComponent<BoxCollider>();
                    if (box == null) box = Undo.AddComponent<BoxCollider>(root);

                    box.center = bounds.center;
                    box.size = new Vector3(
                        Mathf.Max(bounds.size.x, 0.001f),
                        Mathf.Max(bounds.size.y, 0.001f),
                        Mathf.Max(bounds.size.z, 0.001f));

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    changed++;
                }
                catch (Exception ex)
                {
                    Debug.LogError("[ProductMaintenance] Failed on " + path + ": " + ex);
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
        EditorUtility.DisplayDialog("Collider Fit Complete",
            "Updated prefabs: " + changed + "\nSkipped (no usable Renderer bounds or error): " + skipped, "OK");
    }

    private bool TryGetRootLocalBounds(GameObject root, out Bounds bounds)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive);
        bool found = false;
        bounds = new Bounds(Vector3.zero, Vector3.zero);
        Matrix4x4 worldToRoot = root.transform.worldToLocalMatrix;

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled) continue;

            Bounds local = renderer.localBounds;
            Matrix4x4 toRoot = worldToRoot * renderer.transform.localToWorldMatrix;

            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 2; z++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents,
                    new Vector3(x == 0 ? -1f : 1f, y == 0 ? -1f : 1f, z == 0 ? -1f : 1f));
                Vector3 point = toRoot.MultiplyPoint3x4(corner);
                if (!found)
                {
                    bounds = new Bounds(point, Vector3.zero);
                    found = true;
                }
                else bounds.Encapsulate(point);
            }
        }

        return found && bounds.size.sqrMagnitude > 0.000001f;
    }

    private static ProductDatabase FindDatabase()
    {
        string[] guids = AssetDatabase.FindAssets("t:ProductDatabase");
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ProductDatabase database = AssetDatabase.LoadAssetAtPath<ProductDatabase>(path);
            if (database != null) return database;
        }
        return null;
    }
}
