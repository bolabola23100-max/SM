#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(LevelProgressionManager.Reward))]
public class LevelRewardDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float h = EditorGUIUtility.singleLineHeight;
        if (!property.isExpanded) return h;

        h += EditorGUIUtility.standardVerticalSpacing;
        h += FieldHeight(property, "type");
        h += FieldHeight(property, "rewardName");
        h += FieldHeight(property, "image");

        var type = (LevelProgressionManager.RewardType)property.FindPropertyRelative("type").enumValueIndex;
        if (type == LevelProgressionManager.RewardType.Money)
            h += FieldHeight(property, "amount");
        else if (type == LevelProgressionManager.RewardType.Product)
            h += FieldHeight(property, "products");
        else if (type == LevelProgressionManager.RewardType.Expansion)
            h += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

        return h + EditorGUIUtility.standardVerticalSpacing * 2;
    }

    static float FieldHeight(SerializedProperty parent, string name)
    {
        SerializedProperty p = parent.FindPropertyRelative(name);
        return EditorGUI.GetPropertyHeight(p, true) + EditorGUIUtility.standardVerticalSpacing;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        Rect line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(line, property.isExpanded, label, true);

        if (!property.isExpanded)
        {
            EditorGUI.EndProperty();
            return;
        }

        EditorGUI.indentLevel++;
        float y = line.yMax + EditorGUIUtility.standardVerticalSpacing;

        Draw(property, "type", ref y, position);
        Draw(property, "rewardName", ref y, position);
        Draw(property, "image", ref y, position);

        var type = (LevelProgressionManager.RewardType)property.FindPropertyRelative("type").enumValueIndex;
        if (type == LevelProgressionManager.RewardType.Money)
            Draw(property, "amount", ref y, position);
        else if (type == LevelProgressionManager.RewardType.Product)
            Draw(property, "products", ref y, position);
        else if (type == LevelProgressionManager.RewardType.Expansion)
            DrawExpansionStage(property, ref y, position);

        EditorGUI.indentLevel--;
        EditorGUI.EndProperty();
    }

    static void DrawExpansionStage(SerializedProperty parent, ref float y, Rect bounds)
    {
        SerializedProperty stage = parent.FindPropertyRelative("expansionStage");
        Rect r = new Rect(bounds.x, y, bounds.width, EditorGUIUtility.singleLineHeight);

        const int maxStages = 20;
        string[] labels = new string[maxStages];
        int[] values = new int[maxStages];
        for (int i = 0; i < maxStages; i++)
        {
            labels[i] = "Expansion " + (i + 1);
            values[i] = i + 1;
        }

        int selected = Mathf.Clamp(stage.intValue, 1, maxStages);
        stage.intValue = EditorGUI.IntPopup(r, "Expansion Stage", selected, labels, values);
        y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
    }

    static void Draw(SerializedProperty parent, string name, ref float y, Rect bounds)
    {
        SerializedProperty p = parent.FindPropertyRelative(name);
        float h = EditorGUI.GetPropertyHeight(p, true);
        Rect r = new Rect(bounds.x, y, bounds.width, h);
        EditorGUI.PropertyField(r, p, true);
        y += h + EditorGUIUtility.standardVerticalSpacing;
    }
}

[CustomPropertyDrawer(typeof(LevelProgressionManager.ProductUnlock))]
public class LevelProductUnlockDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        if (!property.isExpanded) return EditorGUIUtility.singleLineHeight;
        float line = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
        return line * 5;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        Rect r = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(r, property.isExpanded, label, true);

        if (property.isExpanded)
        {
            EditorGUI.indentLevel++;
            r.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            DrawField(property, "category", ref r);
            DrawField(property, "productPrefab", ref r);
            DrawField(property, "productCount", ref r);
            DrawField(property, "purchasePrice", ref r);
            EditorGUI.indentLevel--;
        }

        EditorGUI.EndProperty();
    }

    static void DrawField(SerializedProperty parent, string name, ref Rect r)
    {
        EditorGUI.PropertyField(r, parent.FindPropertyRelative(name));
        r.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
    }
}
#endif
