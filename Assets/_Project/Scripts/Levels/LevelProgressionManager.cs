using System;
using UnityEngine;

/// <summary>Configurable runtime-only 100 level progression. Level rewards can unlock items for purchase; no persistence.</summary>
public class LevelProgressionManager : MonoBehaviour
{
    public static LevelProgressionManager Instance { get; private set; }

    public enum RewardType { None, Money, Product, Expansion, Furniture, StorePurchaseUnlock, Custom }
    [Serializable] public class Reward
    {
        public RewardType type = RewardType.None;
        [Tooltip("Reward or unlock display name.")] public string rewardName = "";
        [TextArea] public string description = "";
        [Tooltip("Cash amount for Money rewards; item count if relevant.")] public int amount;
        [Tooltip("Price charged when the unlocked item is purchased. This does NOT grant it free.")] public int purchasePrice;
        [Tooltip("Unique ID used by the product/expansion/furniture purchase system.")] public string itemID = "";
    }
    [Serializable] public class Entry
    {
        [Range(1,100)] public int level=1;
        [Min(0)] public int cumulativeXP;
        public string title="Starter";
        public Reward reward=new Reward();
    }

    [SerializeField,Range(1,100)] int currentLevel=1;
    [SerializeField,Min(0)] int totalXP;
    [Header("Level configuration (all 100 entries)")]
    [SerializeField] Entry[] levels = new Entry[100];

    public int CurrentLevel=>currentLevel;
    public int TotalXP=>totalXP;
    public int XPForNextLevel=>currentLevel>=100?GetThreshold(100):GetThreshold(currentLevel+1);
    public int XPNeeded=>currentLevel>=100?0:Mathf.Max(0,GetThreshold(currentLevel+1)-totalXP);
    public float Progress=>currentLevel>=100?1f:Mathf.Clamp01((float)(totalXP-GetThreshold(currentLevel))/Mathf.Max(1,GetThreshold(currentLevel+1)-GetThreshold(currentLevel)));

    public event Action<int,int> LevelUp;
    public event Action<int,int> XPChanged;
    public event Action<int> RewardAvailable;
    /// <summary>Subscribers can deliver cash reward to the game's money manager.</summary>
    public event Action<int,int> MoneyRewardEarned; // level, amount
    /// <summary>Unlocks become available to buy; no free item grant. Subscriber should use itemID and purchasePrice.</summary>
    public event Action<int,Reward> PurchaseUnlockAvailable;
    public event Action<int,Reward> OtherRewardAvailable;

    static readonly string[] Titles={"Starter","Shop Owner","Retailer","Business Owner","Entrepreneur","Market Manager","Supermarket Owner","Retail Tycoon","Market Empire","Supermarket Legend"};

    void Awake()
    {
        if(Instance&&Instance!=this){Destroy(gameObject);return;}
        Instance=this;
        EnsureEntries();
        currentLevel=1; totalXP=0;
    }
    void OnValidate(){EnsureEntries();}
    void EnsureEntries()
    {
        if(levels==null||levels.Length!=100)Array.Resize(ref levels,100);
        for(int i=0;i<100;i++)
        {
            if(levels[i]==null)levels[i]=new Entry();
            levels[i].level=i+1;
            if(i==0&&levels[i].cumulativeXP<0)levels[i].cumulativeXP=0;
            if(i>0&&levels[i].cumulativeXP==0)levels[i].cumulativeXP=DefaultThreshold(i+1);
            if(string.IsNullOrWhiteSpace(levels[i].title))levels[i].title=Titles[i/10];
            if(levels[i].reward==null)levels[i].reward=new Reward();
        }
    }
    int DefaultThreshold(int level)=>level==1?0:Mathf.RoundToInt(55000f*Mathf.Pow((level-1)/99f,1.72f));
    public int GetThreshold(int level){level=Mathf.Clamp(level,1,100);return levels[level-1].cumulativeXP;}
    public string GetTitle(int level){level=Mathf.Clamp(level,1,100);return levels[level-1].title;}
    public Reward GetReward(int level){level=Mathf.Clamp(level,1,100);return levels[level-1].reward;}
    public string GetRewardDescription(int level)
    {
        var r=GetReward(level);
        if(r==null||r.type==RewardType.None)return "No reward configured";
        string description=string.IsNullOrWhiteSpace(r.description)?r.rewardName:r.description;
        if(r.type==RewardType.StorePurchaseUnlock||r.type==RewardType.Product||r.type==RewardType.Expansion||r.type==RewardType.Furniture)
            description+=" (Available to purchase"+(r.purchasePrice>0?" - $"+r.purchasePrice:"")+")";
        if(r.type==RewardType.Money)description+=" (+$"+r.amount+")";
        return description;
    }
    public void AwardXP(int amount,string source="")
    {
        if(amount<=0||currentLevel>=100)return;
        int old=currentLevel;totalXP=Mathf.Max(0,totalXP+amount);Recalculate();XPChanged?.Invoke(totalXP,currentLevel);
        if(currentLevel>old)
        {
            for(int n=old+1;n<=currentLevel;n++){RewardAvailable?.Invoke(n);DispatchReward(n);}
            LevelUp?.Invoke(old,currentLevel);
        }
        if(!string.IsNullOrEmpty(source))Debug.Log("XP +"+amount+" ("+source+"). Total "+totalXP+" Level "+currentLevel,this);
    }
    void DispatchReward(int level)
    {
        Reward r=GetReward(level);if(r==null||r.type==RewardType.None)return;
        if(r.type==RewardType.Money){MoneyRewardEarned?.Invoke(level,Mathf.Max(0,r.amount));return;}
        if(r.type==RewardType.StorePurchaseUnlock||r.type==RewardType.Product||r.type==RewardType.Expansion||r.type==RewardType.Furniture){PurchaseUnlockAvailable?.Invoke(level,r);return;}
        OtherRewardAvailable?.Invoke(level,r);
    }
    void Recalculate(){currentLevel=1;for(int i=2;i<=100;i++){if(totalXP<GetThreshold(i))break;currentLevel=i;}}
}
