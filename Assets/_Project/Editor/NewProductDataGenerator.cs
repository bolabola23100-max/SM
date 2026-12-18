using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public class NewProductDataGenerator : EditorWindow
{
    private DefaultAsset prefabFolder;
    private ProductCategory category = ProductCategory.Fridge;
    private const string DataRoot = "Assets/_Project/Products/Data";
    private const string ProductDatabasePath = DataRoot + "/ProductDatabase.asset";

    [MenuItem("Tools/Supermarket/Generate Product Data From Folder")]
    private static void OpenWindow()
    {
        GetWindow<NewProductDataGenerator>("Product Data Generator");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Generate Product Data", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Select a folder inside Assets that contains product Prefabs. The tool creates ProductData assets, links each prefab, and adds the data to ProductDatabase.", MessageType.Info);

        prefabFolder = (DefaultAsset)EditorGUILayout.ObjectField("Prefab Folder", prefabFolder, typeof(DefaultAsset), false);
        category = (ProductCategory)EditorGUILayout.EnumPopup("Product Category", category);

        using (new EditorGUI.DisabledScope(prefabFolder == null))
        {
            if (GUILayout.Button("Generate Data + Update Database", GUILayout.Height(32)))
                GenerateSelectedFolder();
        }
    }

    private void GenerateSelectedFolder()
    {
        string selectedPath = AssetDatabase.GetAssetPath(prefabFolder);
        if (!AssetDatabase.IsValidFolder(selectedPath) || !selectedPath.StartsWith("Assets/", StringComparison.Ordinal))
        {
            EditorUtility.DisplayDialog("Invalid Folder", "Please select a folder inside the project's Assets folder.", "OK");
            return;
        }

        ProductDatabase database = AssetDatabase.LoadAssetAtPath<ProductDatabase>(ProductDatabasePath);
        if (database == null)
        {
            EditorUtility.DisplayDialog("Database Missing", "ProductDatabase was not found at: " + ProductDatabasePath, "OK");
            return;
        }

        string folderName = Path.GetFileName(selectedPath.TrimEnd('/'));
        string dataFolder = DataRoot + "/" + folderName + " Data";
        EnsureFolder(dataFolder);

        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { selectedPath });
        int createdOrUpdated = 0;
        int linked = 0;

        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string prefabPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefabAsset == null) continue;

                EditorUtility.DisplayProgressBar("Generating Product Data", Path.GetFileName(prefabPath), (float)i / Math.Max(1, guids.Length));

                string fileName = Path.GetFileNameWithoutExtension(prefabPath);
                string dataPath = dataFolder + "/" + fileName + ".asset";
                ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(dataPath);

                if (data == null)
                {
                    data = ScriptableObject.CreateInstance<ProductData>();
                    data.name = fileName;
                    AssetDatabase.CreateAsset(data, dataPath);
                }

                data.productId = fileName.Trim().ToLowerInvariant().Replace(" ", "_");
                data.productName = ToDisplayName(fileName);
                data.category = category;
                data.productPrefab = prefabAsset;

                if (data.buyPrice <= 0f) data.buyPrice = 1f;
                if (data.marketPrice <= 0f) data.marketPrice = 5f;
                if (data.packSize < 1) data.packSize = 12;
                if (data.columns < 1) data.columns = 3;
                if (data.rows < 1) data.rows = 4;
                if (data.layers < 1) data.layers = 1;
                if (data.productHeight <= 0f) data.productHeight = 0.15f;

                EditorUtility.SetDirty(data);
                AddToDatabase(database, data);

                GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    ProductItem item = contents.GetComponentInChildren<ProductItem>(true);
                    if (item == null) item = contents.AddComponent<ProductItem>();
                    item.SetData(data);
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                    linked++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }

                createdOrUpdated++;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        EditorUtility.SetDirty(database);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("Completed",
            "Folder: " + selectedPath + "\nProducts processed: " + createdOrUpdated +
            "\nPrefabs linked: " + linked + "\nData saved in: " + dataFolder, "OK");
    }

    private static void AddToDatabase(ProductDatabase database, ProductData data)
    {
        SerializedObject so = new SerializedObject(database);
        SerializedProperty list = so.FindProperty("products");
        if (list == null || !list.isArray)
        {
            Debug.LogError("ProductDatabase.products list was not found.");
            return;
        }

        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue == data)
                return;

        int index = list.arraySize;
        list.InsertArrayElementAtIndex(index);
        list.GetArrayElementAtIndex(index).objectReferenceValue = data;
        so.ApplyModifiedProperties();
    }

    private static string ToDisplayName(string value)
    {
        string[] words = value.Replace('-', '_').Replace(' ', '_')
            .Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
            words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
        return string.Join(" ", words);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent))
            throw new DirectoryNotFoundException("Parent folder does not exist: " + parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}