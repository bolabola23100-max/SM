using UnityEngine;
public class LevelXPSource:MonoBehaviour{
[SerializeField,Min(1)]int xpAmount=10;[SerializeField]string sourceName="Gameplay event";
public void Award(){if(LevelProgressionManager.Instance)LevelProgressionManager.Instance.AwardXP(xpAmount,sourceName);}
public void Award(int amount){if(LevelProgressionManager.Instance)LevelProgressionManager.Instance.AwardXP(amount,sourceName);}
}