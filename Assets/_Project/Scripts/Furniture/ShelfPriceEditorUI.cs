using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Touch-friendly full-screen editor for a product's shared selling price.</summary>
[DisallowMultipleComponent]
public class ShelfPriceEditorUI : MonoBehaviour
{
    public static bool IsOpen { get; private set; }
    private static ShelfPriceEditorUI instance;
    private Canvas canvas;
    private Image productImage;
    private TMP_Text productName, buyPriceText, marketPriceText, discountedPriceText, profitText, warningText;
    private TMP_InputField priceInput;
    private ProductData currentData;
    private PlayerMovement player;
    private ProductInteraction productInteraction;
    private MobileJoystick joystick;
    private TouchLook touchLook;
    private bool oldMovementLocked, oldLookLocked, oldInteractionEnabled, oldJoystickEnabled, oldTouchLookEnabled;

    public static void Show(ShelfZone zone, ProductData data)
    {
        if (data == null) return;
        if (instance == null)
        {
            GameObject go = new GameObject("ShelfPriceEditorUI");
            instance = go.AddComponent<ShelfPriceEditorUI>();
            DontDestroyOnLoad(go);
        }
        instance.Open(data);
    }

    private void Open(ProductData data)
    {
        if (canvas == null) Build();
        currentData = data;
        ProductDatabase db = ProductDatabase.Instance;
        float basePrice = db != null ? db.GetBaseSellPrice(data.productId) : data.buyPrice;
        productName.text = data.productName;
        productImage.sprite = data.productIcon;
        productImage.enabled = data.productIcon != null;
        buyPriceText.text = "Cost: " + data.buyPrice.ToString("0.00");
        marketPriceText.text = "Market price: " + data.marketPrice.ToString("0.00");
        priceInput.SetTextWithoutNotify(basePrice.ToString("0.00", CultureInfo.InvariantCulture));
        UpdatePreview();
        canvas.gameObject.SetActive(true);
        IsOpen = true;
        FreezePlayer(true);
    }

    private void Build()
    {
        if (EventSystem.current == null)
        {
            GameObject eventSystem = new GameObject("ShelfPriceEventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            DontDestroyOnLoad(eventSystem);
        }

        GameObject canvasGo = new GameObject("ShelfPriceEditorCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(720, 1280);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = Create("Panel", canvasGo.transform, typeof(Image));
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(.06f,.12f); panelRect.anchorMax = new Vector2(.94f,.88f);
        panelRect.offsetMin = Vector2.zero; panelRect.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = new Color(.035f,.07f,.11f,.98f);

        productImage = Create("ProductImage", panel.transform, typeof(Image)).GetComponent<Image>();
        SetRect(productImage.rectTransform,new Vector2(.5f,1f),new Vector2(.5f,1f),new Vector2(0,-28),new Vector2(150,150));
        productImage.preserveAspect=true;

        productName = Text(panel.transform,"Product",30,new Vector2(0,-190),new Vector2(580,55),TextAlignmentOptions.Center);
        buyPriceText = Text(panel.transform,"Buy",22,new Vector2(20,-260),new Vector2(560,42),TextAlignmentOptions.Left);
        marketPriceText = Text(panel.transform,"Market",22,new Vector2(20,-310),new Vector2(560,42),TextAlignmentOptions.Left);
        Text(panel.transform,"Selling price",22,new Vector2(20,-365),new Vector2(560,38),TextAlignmentOptions.Left);

        GameObject inputObject=Create("PriceInput",panel.transform,typeof(Image),typeof(TMP_InputField));
        RectTransform inputRect=inputObject.GetComponent<RectTransform>();
        inputRect.anchorMin=new Vector2(.08f,1f);inputRect.anchorMax=new Vector2(.92f,1f);
        inputRect.pivot=new Vector2(.5f,1f);inputRect.anchoredPosition=new Vector2(0,-410);inputRect.sizeDelta=new Vector2(560,64);
        inputObject.GetComponent<Image>().color=Color.white;
        TMP_Text inputText=Text(inputObject.transform,"0.00",26,new Vector2(14,-8),new Vector2(530,48),TextAlignmentOptions.Left);
        inputText.color=Color.black;
        priceInput=inputObject.GetComponent<TMP_InputField>();
        priceInput.textComponent=inputText;
        priceInput.targetGraphic=inputObject.GetComponent<Image>();
        priceInput.contentType=TMP_InputField.ContentType.DecimalNumber;
        priceInput.onValueChanged.AddListener(_=>UpdatePreview());

        discountedPriceText=Text(panel.transform,"After discount: 0.00",22,new Vector2(20,-490),new Vector2(560,42),TextAlignmentOptions.Left);
        profitText=Text(panel.transform,"Profit: 0.00",23,new Vector2(20,-540),new Vector2(560,45),TextAlignmentOptions.Left);
        warningText=Text(panel.transform,"",19,new Vector2(20,-590),new Vector2(560,54),TextAlignmentOptions.Left);

        Button save=BuildButton(panel.transform,"Save",new Vector2(-145,-680),new Vector2(250,68));
        save.onClick.AddListener(Save);
        Button cancel=BuildButton(panel.transform,"Cancel",new Vector2(145,-680),new Vector2(250,68));
        cancel.onClick.AddListener(Close);
        canvasGo.SetActive(false);
    }

    private void UpdatePreview()
    {
        if(currentData==null||priceInput==null)return;
        if(!decimal.TryParse(priceInput.text,NumberStyles.Number,CultureInfo.InvariantCulture,out decimal entered))
        {
            discountedPriceText.text="After discount: —";profitText.text="Enter a valid price";warningText.text="";return;
        }
        decimal discount=ProductDatabase.Instance!=null
            ? (decimal)ProductDatabase.Instance.GetDiscountPercent(currentData.productId) : 0m;
        decimal effective=entered*(1m-Math.Min(100m,Math.Max(0m,discount))/100m);
        decimal profit=effective-(decimal)currentData.buyPrice;
        discountedPriceText.text="After discount: "+effective.ToString("0.00",CultureInfo.InvariantCulture);
        profitText.text=profit>=0m
            ?"Profit per item: "+profit.ToString("0.00",CultureInfo.InvariantCulture)
            :"Loss: "+Math.Abs(profit).ToString("0.00",CultureInfo.InvariantCulture);
        profitText.color=profit>=0m?new Color(.2f,.9f,.35f):new Color(1f,.25f,.25f);
        warningText.text=effective>(decimal)currentData.marketPrice
            ?"Warning: The price is above the market price. Customers may refuse to buy."
            :(discount>0m?"Current discount: "+discount.ToString("0.#",CultureInfo.InvariantCulture)+"%":"");
        warningText.color=effective>(decimal)currentData.marketPrice?new Color(1f,.72f,.2f):Color.white;
    }

    private void Save()
    {
        if(currentData==null||!decimal.TryParse(priceInput.text,NumberStyles.Number,CultureInfo.InvariantCulture,out decimal amount)||amount<0m)
        { warningText.text="Enter a valid price greater than or equal to zero.";warningText.color=Color.red;return; }
        if(ProductDatabase.Instance==null||!ProductDatabase.Instance.SetSellPrice(currentData.productId,(float)amount))
        { warningText.text="Could not save the price.";warningText.color=Color.red;return; }
        Close();
    }

    private void Close()
    {
        IsOpen=false;
        if(canvas!=null)canvas.gameObject.SetActive(false);
        FreezePlayer(false);
        currentData=null;
    }

    private void FreezePlayer(bool freeze)
    {
        if(player==null)player=FindFirstObjectByType<PlayerMovement>();
        if(player!=null)
        {
            if(freeze)
            {
                oldMovementLocked=player.MovementLocked;oldLookLocked=player.LookLocked;
                player.MovementLocked=true;player.LookLocked=true;
            }
            else {player.MovementLocked=oldMovementLocked;player.LookLocked=oldLookLocked;}
        }
        if(productInteraction==null)productInteraction=FindFirstObjectByType<ProductInteraction>();
        if(joystick==null)joystick=FindFirstObjectByType<MobileJoystick>();
        if(touchLook==null)touchLook=FindFirstObjectByType<TouchLook>();
        if(freeze)
        {
            oldInteractionEnabled=productInteraction!=null&&productInteraction.enabled;
            oldJoystickEnabled=joystick!=null&&joystick.enabled;
            oldTouchLookEnabled=touchLook!=null&&touchLook.enabled;
            if(productInteraction)productInteraction.enabled=false;
            if(joystick)joystick.enabled=false;
            if(touchLook)touchLook.enabled=false;
        }
        else
        {
            if(productInteraction)productInteraction.enabled=oldInteractionEnabled;
            if(joystick)joystick.enabled=oldJoystickEnabled;
            if(touchLook)touchLook.enabled=oldTouchLookEnabled;
        }
    }

    private static GameObject Create(string name,Transform parent,params Type[] components)
    {
        GameObject go=new GameObject(name,components);go.transform.SetParent(parent,false);return go;
    }
    private static void SetRect(RectTransform rect,Vector2 amin,Vector2 amax,Vector2 pos,Vector2 size)
    {
        rect.anchorMin=amin;rect.anchorMax=amax;rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=pos;rect.sizeDelta=size;
    }
    private static TMP_Text Text(Transform parent,string value,int size,Vector2 pos,Vector2 dimensions,TextAlignmentOptions align)
    {
        GameObject go=Create("Text_"+Guid.NewGuid().ToString("N"),parent,typeof(RectTransform),typeof(TextMeshProUGUI));
        RectTransform r=go.GetComponent<RectTransform>();r.anchorMin=new Vector2(.5f,1f);r.anchorMax=new Vector2(.5f,1f);r.pivot=new Vector2(.5f,1f);r.anchoredPosition=pos;r.sizeDelta=dimensions;
        TMP_Text t=go.GetComponent<TMP_Text>();t.text=value;t.font=TMP_Settings.defaultFontAsset;t.fontSize=size;t.color=Color.white;t.alignment=align;t.raycastTarget=false;return t;
    }
    private static Button BuildButton(Transform parent,string label,Vector2 pos,Vector2 size)
    {
        GameObject go=Create("Button_"+label,parent,typeof(RectTransform),typeof(Image),typeof(Button));
        RectTransform r=go.GetComponent<RectTransform>();r.anchorMin=new Vector2(.5f,1f);r.anchorMax=new Vector2(.5f,1f);r.pivot=new Vector2(.5f,1f);r.anchoredPosition=pos;r.sizeDelta=size;
        Image image=go.GetComponent<Image>();image.color=new Color(.08f,.42f,.3f);
        Button b=go.GetComponent<Button>();b.targetGraphic=image;
        TMP_Text t=Text(go.transform,label,23,Vector2.zero,size,TextAlignmentOptions.Center);
        RectTransform tr=t.rectTransform;tr.anchorMin=Vector2.zero;tr.anchorMax=Vector2.one;tr.pivot=new Vector2(.5f,.5f);tr.anchoredPosition=Vector2.zero;tr.sizeDelta=Vector2.zero;
        return b;
    }
}
