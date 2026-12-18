#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Setup Customer
/// Builds the Animator Controller (Speed param, Idle/Walk), the customer prefab,
/// and adds + wires CustomerSystem in the open scene. Put this file in Assets/_Project/Editor/.
/// </summary>
public class CustomerSetupWindow : EditorWindow
{
    private GameObject characterModel;
    private Object idleSource;
    private Object walkSource;

    private const string ControllerPath = "Assets/_Project/Animations/CustomerController.controller";
    private const string PrefabFolder = "Assets/_Project/Prefabs/Customers";
    private const string PrefabPath = PrefabFolder + "/Customer.prefab";

    [MenuItem("Tools/Setup Customer")]
    private static void Open() => GetWindow<CustomerSetupWindow>("Setup Customer");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "1) Drag the character model (FBX).\n" +
            "2) Drag the Idle and Walk FBX files (or clips).\n" +
            "3) Press Create. Leave the model empty to use a simple capsule (no animation).",
            MessageType.Info);

        characterModel = (GameObject)EditorGUILayout.ObjectField("Character Model", characterModel, typeof(GameObject), false);
        idleSource = EditorGUILayout.ObjectField("Idle (FBX or clip)", idleSource, typeof(Object), false);
        walkSource = EditorGUILayout.ObjectField("Walk (FBX or clip)", walkSource, typeof(Object), false);

        EditorGUILayout.Space();
        if (GUILayout.Button("Create Customer", GUILayout.Height(32))) Build();
    }

    private void Build()
    {
        EnsureFolder("Assets/_Project/Animations");
        EnsureFolder("Assets/_Project/Prefabs");
        EnsureFolder(PrefabFolder);

        AnimatorController controller = null;
        if (characterModel != null)
        {
            AnimationClip idle = GetClip(idleSource);
            AnimationClip walk = GetClip(walkSource);
            if (idle == null || walk == null)
            {
                EditorUtility.DisplayDialog("Setup Customer", "Could not find an Idle and a Walk animation clip.", "OK");
                return;
            }
            controller = BuildController(idle, walk);
        }

        GameObject root = BuildRoot(controller);
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        DestroyImmediate(root);

        CheckoutManager manager = Object.FindFirstObjectByType<CheckoutManager>();
        if (manager == null)
        {
            EditorUtility.DisplayDialog("Setup Customer",
                "Prefab created, but CheckoutManager was not found. Open MainScene and run this again.", "OK");
            return;
        }

        CustomerSystem system = manager.GetComponent<CustomerSystem>();
        if (system == null) system = Undo.AddComponent<CustomerSystem>(manager.gameObject);
        Undo.RecordObject(system, "Assign customer prefab");
        system.customerPrefab = prefab;
        EditorUtility.SetDirty(system);
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);

        Selection.activeObject = prefab;
        EditorUtility.DisplayDialog("Setup Customer", "Done. Save the scene (Ctrl+S) and press Play.", "OK");
    }

    private AnimatorController BuildController(AnimationClip idle, AnimationClip walk)
    {
        if (File.Exists(ControllerPath)) AssetDatabase.DeleteAsset(ControllerPath);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState idleState = machine.AddState("Idle");
        idleState.motion = idle;
        AnimatorState walkState = machine.AddState("Walk");
        walkState.motion = walk;
        machine.defaultState = idleState;

        AnimatorStateTransition toWalk = idleState.AddTransition(walkState);
        toWalk.hasExitTime = false;
        toWalk.duration = 0.1f;
        toWalk.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");

        AnimatorStateTransition toIdle = walkState.AddTransition(idleState);
        toIdle.hasExitTime = false;
        toIdle.duration = 0.1f;
        toIdle.AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        return controller;
    }

    private GameObject BuildRoot(AnimatorController controller)
    {
        GameObject root;
        if (characterModel == null)
        {
            root = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            root.name = "Customer";
        }
        else
        {
            root = new GameObject("Customer");
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(characterModel);
            model.transform.SetParent(root.transform, false);

            Animator animator = model.GetComponentInChildren<Animator>(true);
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
        }

        if (root.GetComponent<CustomerAgent>() == null) root.AddComponent<CustomerAgent>();
        return root;
    }

    private static AnimationClip GetClip(Object source)
    {
        if (source == null) return null;
        if (source is AnimationClip direct) return direct;

        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(source)))
        {
            AnimationClip clip = asset as AnimationClip;
            if (clip != null && !clip.name.StartsWith("__preview__")) return clip;
        }
        return null;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace("\\", "/");
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
#endif