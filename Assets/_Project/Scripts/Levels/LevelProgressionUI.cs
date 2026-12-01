using UnityEngine; using UnityEngine.UI; using TMPro;
public class LevelProgressionUI : MonoBehaviour{
[SerializeField] TMP_Text levelText,titleText,xpText,nextRewardText,levelUpMessage; [SerializeField] Slider progressSlider; [SerializeField] GameObject levelUpPanel; LevelProgressionManager manager;
void OnEnable(){manager=LevelProgressionManager.Instance;if(manager==null)return;manager.XPChanged+=Refresh;manager.LevelUp+=OnLevelUp;Refresh(manager.TotalXP,manager.CurrentLevel);if(levelUpPanel)levelUpPanel.SetActive(false);}
void OnDisable(){if(manager==null)return;manager.XPChanged-=Refresh;manager.LevelUp-=OnLevelUp;}
public void Refresh(int total,int level){if(manager==null)manager=LevelProgressionManager.Instance;if(manager==null)return;level=manager.CurrentLevel;if(levelText)levelText.text="LEVEL "+level;if(titleText)titleText.text=manager.GetTitle(level);if(xpText)xpText.text=level>=100?"MAX LEVEL":total+" / "+manager.XPForNextLevel+" XP";if(progressSlider)progressSlider.value=manager.Progress;if(nextRewardText)nextRewardText.text=level>=100?"All rewards unlocked":"Next: Level "+(level+1)+" - "+manager.GetRewardDescription(level+1);}
void OnLevelUp(int oldLevel,int newLevel){if(levelUpPanel)levelUpPanel.SetActive(true);if(levelUpMessage)levelUpMessage.text="LEVEL UP!\\nLEVEL "+newLevel;Refresh(manager.TotalXP,newLevel);}
public void CloseLevelUpPanel(){if(levelUpPanel)levelUpPanel.SetActive(false);}
}