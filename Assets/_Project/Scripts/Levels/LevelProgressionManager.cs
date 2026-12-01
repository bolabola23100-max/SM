using System;
using UnityEngine;

/// <summary>Runtime-only progression through 100 levels. Persistence intentionally omitted.</summary>
public class LevelProgressionManager : MonoBehaviour
{
    public static LevelProgressionManager Instance { get; private set; }
    [Serializable] public class Reward { public string description="New content"; public string unlockKey=""; }
    [Serializable] public class Entry { [Range(1,100)] public int level=1; [Min(0)] public int cumulativeXP; public string title="Starter"; public Reward reward=new Reward(); }
    [SerializeField,Range(1,100)] int currentLevel=1;
    [SerializeField,Min(0)] int totalXP;
    [Header("Optional custom 100-entry data")]
    [SerializeField] bool useCustomData;
    [SerializeField] Entry[] entries=new Entry[100];
    public int CurrentLevel=>currentLevel; public int TotalXP=>totalXP;
    public int XPForNextLevel=>currentLevel==100?GetThreshold(100):GetThreshold(currentLevel+1);
    public int XPNeeded=>currentLevel==100?0:Mathf.Max(0,GetThreshold(currentLevel+1)-totalXP);
    public float Progress=>currentLevel==100?1f:Mathf.Clamp01((float)(totalXP-GetThreshold(currentLevel))/Mathf.Max(1,GetThreshold(currentLevel+1)-GetThreshold(currentLevel)));
    public event Action<int,int> LevelUp; public event Action<string> UnlockGranted; public event Action<int,int> XPChanged; public event Action<int> RewardAvailable;
    static readonly string[] Titles={"Starter","Shop Owner","Retailer","Business Owner","Entrepreneur","Market Manager","Supermarket Owner","Retail Tycoon","Market Empire","Supermarket Legend"};
    void Awake(){if(Instance&&Instance!=this){Destroy(gameObject);return;}Instance=this;currentLevel=1;totalXP=0;}
    public void AwardXP(int amount,string source=""){if(amount<=0||currentLevel>=100)return;int old=currentLevel;totalXP=Mathf.Max(0,totalXP+amount);Recalculate();XPChanged?.Invoke(totalXP,currentLevel);if(currentLevel>old){for(int n=old+1;n<=currentLevel;n++){RewardAvailable?.Invoke(n);var key=GetRewardKey(n);if(!string.IsNullOrWhiteSpace(key))UnlockGranted?.Invoke(key);}LevelUp?.Invoke(old,currentLevel);}if(!string.IsNullOrEmpty(source))Debug.Log("XP +"+amount+" ("+source+"). Total "+totalXP+" Level "+currentLevel,this);}
    public int GetThreshold(int level){level=Mathf.Clamp(level,1,100);if(useCustomData&&entries!=null&&entries.Length==100&&entries[level-1]!=null)return Mathf.Max(0,entries[level-1].cumulativeXP);return level==1?0:Mathf.RoundToInt(55000f*Mathf.Pow((level-1)/99f,1.72f));}
    public string GetTitle(int level){level=Mathf.Clamp(level,1,100);if(useCustomData&&entries!=null&&entries.Length==100&&entries[level-1]!=null)return entries[level-1].title;return Titles[(level-1)/10];}
    public string GetRewardDescription(int level){level=Mathf.Clamp(level,1,100);if(useCustomData&&entries!=null&&entries.Length==100&&entries[level-1]!=null&&entries[level-1].reward!=null)return entries[level-1].reward.description;return level%10==0?(level==100?"Legend reward":"Major expansion"):level%5==0?"Cash reward":"New content";}
    public string GetRewardKey(int level){level=Mathf.Clamp(level,1,100);return useCustomData&&entries!=null&&entries.Length==100&&entries[level-1]!=null&&entries[level-1].reward!=null?entries[level-1].reward.unlockKey:"";}
    void Recalculate(){currentLevel=1;for(int i=2;i<=100;i++){if(totalXP<GetThreshold(i))break;currentLevel=i;}}
    [ContextMenu("Generate Custom 100 Level Data")] void Generate(){entries=new Entry[100];for(int i=0;i<100;i++)entries[i]=new Entry{level=i+1,cumulativeXP=i==0?0:Mathf.RoundToInt(55000f*Mathf.Pow(i/99f,1.72f)),title=Titles[i/10],reward=new Reward{description=(i+1)%10==0?"Major expansion":(i+1)%5==0?"Cash reward":"New content",unlockKey=""}};useCustomData=true;}
}