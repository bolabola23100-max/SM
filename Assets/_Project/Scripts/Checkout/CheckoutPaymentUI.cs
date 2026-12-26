using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class CheckoutPaymentUI : MonoBehaviour
{
    private CheckoutManager checkout;
    private GameObject canvasObject;
    private TMP_Text titleText, totalText, enteredText, statusText, changeText;
    private long cashTenderedCents, dueCents;
    private string cardInput = "0";
    private bool cardMode, employeeMode;
    private static readonly long[] Denominations = {10000,5000,2000,1000,500,100,50,25,10,5,1};
    private static readonly string[] Labels = {"100","50","20","10","5","1","0.50","0.25","0.10","0.05","0.01"};

    public void Initialize(CheckoutManager manager) { checkout=manager; if(canvasObject==null) Build(); }

    public void BeginPayment(long originalCents,long finalCents,bool useCard,bool employee)
    {
        dueCents=finalCents; cardMode=useCard; employeeMode=employee;
        cashTenderedCents=0; cardInput="0";
        if(canvasObject==null) Build();
        if(canvasObject==null) return;
        titleText.text=cardMode?"CARD PAYMENT":"CASH PAYMENT";
        totalText.text="TOTAL AFTER DISCOUNT: "+Format(finalCents);
        enteredText.text=cardMode?"CARD AMOUNT: 0.00":"CASH RECEIVED: 0.00";
        changeText.text="";
        statusText.text=cardMode?"Enter the exact amount on the keypad.":"Add cash denominations, then confirm.";
        SetModeVisibility(); canvasObject.SetActive(true);
    }

    public void ShowPendingPayment(){if(canvasObject!=null)canvasObject.SetActive(true);}
    public void ConfirmEmployeePayment(){if(employeeMode&&checkout!=null&&checkout.HasPendingPayment)checkout.ConfirmPayment(dueCents,cardMode);}
    public void ShowError(string message){if(statusText!=null)statusText.text=message;}
    public void PaymentFinished(long changeCents)
    {
        if(statusText!=null)statusText.text="Payment accepted.";
        if(changeText!=null)changeText.text=changeCents>0?"CHANGE: "+Format(changeCents):"";
        if(canvasObject!=null)canvasObject.SetActive(false);
    }

    private void Build()
    {
        Transform surface=checkout!=null?checkout.PaymentScreenPoint:null;
        if(surface==null){Debug.LogError("[CheckoutPaymentUI] Assign Checkout Screen Point on CheckoutManager.");return;}
        canvasObject=new GameObject("CheckoutPaymentCanvas",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
        Canvas canvas=canvasObject.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;
        canvas.worldCamera=checkout.PaymentCamera!=null?checkout.PaymentCamera:Camera.main;
        canvas.overrideSorting=true;canvas.sortingOrder=65;
        RectTransform root=canvasObject.GetComponent<RectTransform>();root.sizeDelta=new Vector2(380,500);
        root.localScale=Vector3.one*(0.65f/380f);root.SetParent(surface,false);root.localPosition=Vector3.zero;root.localRotation=Quaternion.identity;
        GameObject panel=MakeObject("PaymentPanel",canvasObject.transform,typeof(Image));
        RectTransform pr=panel.GetComponent<RectTransform>();pr.anchorMin=Vector2.zero;pr.anchorMax=Vector2.one;pr.offsetMin=Vector2.zero;pr.offsetMax=Vector2.zero;
        panel.GetComponent<Image>().color=new Color(.035f,.10f,.18f,.98f);
        titleText=MakeText(panel.transform,"PAYMENT",23,new Vector2(12,-10),new Vector2(356,34),TextAlignmentOptions.Center);
        totalText=MakeText(panel.transform,"TOTAL: 0.00",18,new Vector2(12,-50),new Vector2(356,30),TextAlignmentOptions.Center);
        enteredText=MakeText(panel.transform,"ENTERED: 0.00",17,new Vector2(12,-84),new Vector2(356,28),TextAlignmentOptions.Center);
        changeText=MakeText(panel.transform,"",16,new Vector2(12,-114),new Vector2(356,24),TextAlignmentOptions.Center);
        statusText=MakeText(panel.transform,"",12,new Vector2(12,-140),new Vector2(356,32),TextAlignmentOptions.Center);
        for(int i=0;i<Denominations.Length;i++)
        {
            int index=i,col=i%4,row=i/4;
            CreateButton(panel.transform,"Cash_"+i,Labels[i],new Vector2(10+col*90,-185-row*48),new Vector2(82,40),()=>AddCash(Denominations[index]));
        }
        CreateButton(panel.transform,"CashClear","CLEAR",new Vector2(10,-335),new Vector2(110,42),ClearCash);
        CreateButton(panel.transform,"CashConfirm","CONFIRM",new Vector2(130,-335),new Vector2(240,42),ConfirmCash);
        string[] keys={"1","2","3","4","5","6","7","8","9",".","0","DEL"};
        for(int i=0;i<keys.Length;i++)
        {
            string key=keys[i];int col=i%3,row=i/3;
            CreateButton(panel.transform,"Card_"+key,key,new Vector2(42+col*100,-185-row*48),new Vector2(90,40),()=>PressCardKey(key));
        }
        CreateButton(panel.transform,"CardClear","CLEAR",new Vector2(10,-385),new Vector2(110,42),ClearCard);
        CreateButton(panel.transform,"CardConfirm","CONFIRM",new Vector2(130,-385),new Vector2(240,42),ConfirmCard);
        canvasObject.SetActive(false);
    }

    private void SetModeVisibility()
    {
        if(canvasObject==null||canvasObject.transform.childCount==0)return;
        Transform panel=canvasObject.transform.GetChild(0);
        foreach(Transform child in panel)
        {
            bool cash=child.name.StartsWith("Cash"),card=child.name.StartsWith("Card");
            if(cash||card)child.gameObject.SetActive(cardMode?card:cash);
        }
    }
    private void AddCash(long cents){cashTenderedCents+=cents;enteredText.text="CASH RECEIVED: "+Format(cashTenderedCents);long change=cashTenderedCents-dueCents;changeText.text=change>=0?"CHANGE: "+Format(change):"REMAINING: "+Format(-change);statusText.text="Cash added.";}
    private void ClearCash(){cashTenderedCents=0;enteredText.text="CASH RECEIVED: 0.00";changeText.text="";statusText.text="Cash cleared.";}
    private void ConfirmCash(){if(checkout!=null)checkout.ConfirmPayment(cashTenderedCents,false);}
    private void PressCardKey(string key)
    {
        if(key=="DEL"){if(cardInput.Length>0)cardInput=cardInput.Substring(0,cardInput.Length-1);if(string.IsNullOrEmpty(cardInput))cardInput="0";}
        else if(key=="."){if(!cardInput.Contains("."))cardInput+=".";}
        else{int dot=cardInput.IndexOf('.');if(dot>=0&&cardInput.Length-dot>2)return;if(cardInput=="0")cardInput=key;else cardInput+=key;}
        UpdateCardDisplay();
    }
    private void UpdateCardDisplay(){if(decimal.TryParse(cardInput,NumberStyles.Number,CultureInfo.InvariantCulture,out decimal value))enteredText.text="CARD AMOUNT: "+value.ToString("0.00",CultureInfo.InvariantCulture);else enteredText.text="CARD AMOUNT: "+cardInput;changeText.text="";}
    private void ClearCard(){cardInput="0";UpdateCardDisplay();statusText.text="Card amount cleared.";}
    private void ConfirmCard(){if(!decimal.TryParse(cardInput,NumberStyles.Number,CultureInfo.InvariantCulture,out decimal amount)){statusText.text="Invalid card amount.";return;}long cents=(long)decimal.Round(amount*100m,0,MidpointRounding.AwayFromZero);if(checkout!=null)checkout.ConfirmPayment(cents,true);}
    private static string Format(long cents)=>(cents/100m).ToString("0.00",CultureInfo.InvariantCulture);
    private static GameObject MakeObject(string name,Transform parent,params Type[] components){GameObject go=new GameObject(name,components);go.transform.SetParent(parent,false);return go;}
    private static TMP_Text MakeText(Transform parent,string value,int size,Vector2 pos,Vector2 dimensions,TextAlignmentOptions alignment)
    {
        GameObject go=MakeObject("Text_"+Guid.NewGuid().ToString("N"),parent,typeof(RectTransform),typeof(TextMeshProUGUI));
        RectTransform rect=go.GetComponent<RectTransform>();rect.anchorMin=new Vector2(0,1);rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);rect.anchoredPosition=pos;rect.sizeDelta=dimensions;
        TMP_Text text=go.GetComponent<TMP_Text>();text.text=value;text.font=TMP_Settings.defaultFontAsset;text.fontSize=size;text.alignment=alignment;text.color=Color.white;text.raycastTarget=false;return text;
    }
    private static void CreateButton(Transform parent,string name,string label,Vector2 pos,Vector2 size,UnityEngine.Events.UnityAction action)
    {
        GameObject go=MakeObject(name,parent,typeof(RectTransform),typeof(Image),typeof(Button));RectTransform rect=go.GetComponent<RectTransform>();
        rect.anchorMin=new Vector2(0,1);rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);rect.anchoredPosition=pos;rect.sizeDelta=size;
        Image image=go.GetComponent<Image>();image.color=new Color(.10f,.34f,.34f);Button button=go.GetComponent<Button>();button.targetGraphic=image;button.onClick.AddListener(action);
        TMP_Text text=MakeText(go.transform,label,15,Vector2.zero,size,TextAlignmentOptions.Center);RectTransform tr=text.GetComponent<RectTransform>();tr.anchorMin=Vector2.zero;tr.anchorMax=Vector2.one;tr.pivot=new Vector2(.5f,.5f);tr.anchoredPosition=Vector2.zero;tr.sizeDelta=Vector2.zero;
    }
}
