using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>Runtime-only level screen with safely referenced TMP header text and card layout.</summary>
public class LevelsPageRuntime : MonoBehaviour
{
    [SerializeField] bool createEntryButton = true;
    [SerializeField] Vector2 buttonOffset = new Vector2(18, 18);
    Canvas canvas;
    GameObject panel;
    LevelProgressionManager manager;
    TMP_Text statusText;

    void Start()
    {
        manager = LevelProgressionManager.Instance;
        if (manager == null) { Debug.LogWarning("LevelsPageRuntime: LevelProgressionManager not found."); return; }
        CreateCanvas();
        if (createEntryButton) CreateEntryButton();
        manager.XPChanged += Refresh;
        manager.LevelUp += HandleLevelUp;
    }
    void OnDestroy()
    {
        if (manager != null) { manager.XPChanged -= Refresh; manager.LevelUp -= HandleLevelUp; }
    }
    void CreateCanvas()
    {
        var go = new GameObject("LevelsRuntimeCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 80;
        var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1080,1920); scaler.matchWidthOrHeight = .5f;
    }
    void CreateEntryButton()
    {
        var b = MakeButton(canvas.transform, "LEVELS", new Vector2(220,100), Vector2.zero, Vector2.zero);
        b.GetComponent<RectTransform>().anchoredPosition=buttonOffset; b.onClick.AddListener(Open);
    }
    public void Open()
    {
        if(manager==null)return;
        if(panel!=null){panel.SetActive(true);Refresh(manager.TotalXP,manager.CurrentLevel);return;}
        panel=new GameObject("LevelsPanel",typeof(Image));panel.transform.SetParent(canvas.transform,false);
        var rt=panel.GetComponent<RectTransform>();rt.anchorMin=new Vector2(.06f,.06f);rt.anchorMax=new Vector2(.94f,.94f);rt.offsetMin=rt.offsetMax=Vector2.zero;
        panel.GetComponent<Image>().color=new Color(.08f,.1f,.14f,.97f);
        AddText(panel.transform,"LEVEL PROGRESSION",34,new Vector2(0,-45),new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(900,80),TextAlignmentOptions.Center);
        statusText=AddText(panel.transform,"",24,new Vector2(0,-115),new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(900,70),TextAlignmentOptions.Center);
        var close=MakeButton(panel.transform,"CLOSE",new Vector2(200,80),Vector2.zero,Vector2.zero);close.GetComponent<RectTransform>().anchoredPosition=new Vector2(20,20);close.onClick.AddListener(()=>panel.SetActive(false));
        var scrollGO=new GameObject("LevelScroll",typeof(Image),typeof(ScrollRect));scrollGO.transform.SetParent(panel.transform,false);
        var srt=scrollGO.GetComponent<RectTransform>();srt.anchorMin=new Vector2(.04f,.14f);srt.anchorMax=new Vector2(.96f,.78f);srt.offsetMin=srt.offsetMax=Vector2.zero;
        scrollGO.GetComponent<Image>().color=new Color(.12f,.14f,.18f,.8f);
        var scroll=scrollGO.GetComponent<ScrollRect>();scroll.horizontal=false;scroll.vertical=true;
        var viewport=new GameObject("Viewport",typeof(RectTransform),typeof(Image),typeof(Mask));viewport.transform.SetParent(scrollGO.transform,false);
        var vrt=viewport.GetComponent<RectTransform>();vrt.anchorMin=Vector2.zero;vrt.anchorMax=Vector2.one;vrt.offsetMin=vrt.offsetMax=Vector2.zero;viewport.GetComponent<Image>().color=Color.white;viewport.GetComponent<Mask>().showMaskGraphic=false;scroll.viewport=vrt;
        var contentGO=new GameObject("Content",typeof(RectTransform),typeof(VerticalLayoutGroup),typeof(ContentSizeFitter));contentGO.transform.SetParent(viewport.transform,false);
        var crt=contentGO.GetComponent<RectTransform>();crt.anchorMin=new Vector2(0,1);crt.anchorMax=new Vector2(1,1);crt.pivot=new Vector2(.5f,1);crt.offsetMin=crt.offsetMax=Vector2.zero;
        var layout=contentGO.GetComponent<VerticalLayoutGroup>();layout.spacing=10;layout.padding=new RectOffset(16,16,16,16);layout.childControlWidth=true;layout.childControlHeight=false;layout.childForceExpandWidth=true;layout.childForceExpandHeight=false;
        contentGO.GetComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;scroll.content=crt;
        for(int i=1;i<=100;i++)CreateLevelCard(contentGO.transform,i);
        Refresh(manager.TotalXP,manager.CurrentLevel);
    }
    void CreateLevelCard(Transform parent,int level)
    {
        var card=new GameObject("Level "+level,typeof(Image),typeof(LayoutElement));card.transform.SetParent(parent,false);
        card.GetComponent<Image>().color=level<=manager.CurrentLevel?new Color(.18f,.34f,.25f):new Color(.19f,.21f,.25f);
        var le=card.GetComponent<LayoutElement>();le.preferredHeight=130;le.minHeight=130;
        var main=AddText(card.transform,"LEVEL "+level+"  •  "+manager.GetTitle(level)+"\n"+manager.GetRewardDescription(level),22,new Vector2(0,0),new Vector2(0,0),new Vector2(1,1),new Vector2(.5f,.5f),new Vector2(-190,-12),TextAlignmentOptions.Center);
        main.margin=new Vector4(18,12,165,12);main.textWrappingMode=TextWrappingModes.Normal;main.overflowMode=TextOverflowModes.Ellipsis;
        string state=level==manager.CurrentLevel?"CURRENT":level<manager.CurrentLevel?"UNLOCKED":"LOCKED";
        var stateText=AddText(card.transform,state,18,new Vector2(-18,0),new Vector2(1,.5f),new Vector2(1,.5f),new Vector2(1,.5f),new Vector2(150,60),TextAlignmentOptions.Right);
        stateText.fontStyle=FontStyles.Bold;stateText.textWrappingMode=TextWrappingModes.NoWrap;
    }
    void Refresh(int total,int level)
    {
        if(panel==null||statusText==null||manager==null)return;
        statusText.text="Current Level: "+manager.CurrentLevel+"  |  "+manager.TotalXP+" XP";
    }
    void HandleLevelUp(int oldLevel,int newLevel){if(panel!=null&&panel.activeSelf)Refresh(manager.TotalXP,newLevel);}
    Button MakeButton(Transform parent,string label,Vector2 size,Vector2 anchor,Vector2 pivot)
    {
        var go=new GameObject(label+"Button",typeof(Image),typeof(Button));go.transform.SetParent(parent,false);
        var rt=go.GetComponent<RectTransform>();rt.sizeDelta=size;rt.anchorMin=rt.anchorMax=anchor;rt.pivot=pivot;go.GetComponent<Image>().color=new Color(.24f,.48f,.32f);
        AddText(go.transform,label,24,Vector2.zero,new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(.5f,.5f),size,TextAlignmentOptions.Center);
        return go.GetComponent<Button>();
    }
    TMP_Text AddText(Transform parent,string value,int fontSize,Vector2 pos,Vector2 anchorMin,Vector2 anchorMax,Vector2 pivot,Vector2 size,TextAlignmentOptions align)
    {
        var go=new GameObject("Text",typeof(RectTransform),typeof(TextMeshProUGUI));go.transform.SetParent(parent,false);
        var rt=go.GetComponent<RectTransform>();rt.anchorMin=anchorMin;rt.anchorMax=anchorMax;rt.pivot=pivot;rt.anchoredPosition=pos;rt.sizeDelta=size;
        var t=go.GetComponent<TextMeshProUGUI>();t.text=value;t.fontSize=fontSize;t.alignment=align;t.color=Color.white;t.textWrappingMode=TextWrappingModes.Normal;t.raycastTarget=false;
        t.margin=Vector4.zero;t.overflowMode=TextOverflowModes.Overflow;return t;
    }
}
