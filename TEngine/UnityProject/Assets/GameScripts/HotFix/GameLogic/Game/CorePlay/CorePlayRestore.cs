using System;
using System.Collections.Generic;
using GameLogic.Data;

namespace GameLogic.GamePlay.CorePlay
{
    /// <summary>
    /// 当前关卡的答题存档和最高解锁进度。
    /// </summary>
    [Serializable]
    public class CorePlaySaveData
    {
        public int currentLevelId = 1;

        // 旧存档缺少该字段时，从 currentLevelId 迁移。末关通关后允许保存 MaxLevelId + 1。
        public int unlockedLevelId;

        /// <summary>仅累计当前关卡的进入次数，推进下一关时清零。</summary>
        public int enterCount;

        /// <summary>当前关卡已找到的答案索引</summary>
        public List<int> foundAnswerIndices = new List<int>();

        /// <summary>
        /// 当前关卡的关卡数据快照 —— 缓存玩家开始该关卡时的关卡配置，
        /// 确保即使后续配置更新，玩家的进度仍然基于当时的关卡数据。
        /// 为 null 表示尚未缓存（首次进入，应从配置加载）。
        /// </summary>
        public TextLevelData cachedLevelData;
    }

    public class CorePlayRestore : IRestoreData
    {
        public CorePlaySaveData SaveData { get; private set; }
        public int CurrentLevelId => SaveData?.currentLevelId ?? 1;
        public int UnlockedLevelId => SaveData?.unlockedLevelId ?? 1;

        public void InitOrResetData()
        {
            SaveData = new CorePlaySaveData { currentLevelId = 1, unlockedLevelId = 1 };
        }

        /// <summary>从存档数据恢复</summary>
        public void LoadFromData(CorePlaySaveData data)
        {
            SaveData = data ?? new CorePlaySaveData();
            SaveData.currentLevelId = Math.Max(1, SaveData.currentLevelId);
            if (SaveData.unlockedLevelId <= 0) SaveData.unlockedLevelId = SaveData.currentLevelId;
            SaveData.foundAnswerIndices ??= new List<int>();
        }

        public void SelectLevel(int levelId)
        {
            if (SaveData == null) InitOrResetData();
            if (SaveData.currentLevelId != levelId) ResetCurrentLevel(levelId);
        }

        public void JumpToLevel(int levelId, bool overwriteUnlockedLevel)
        {
            if (SaveData == null) InitOrResetData();
            ResetCurrentLevel(levelId);
            SaveData.unlockedLevelId = overwriteUnlockedLevel ? levelId : Math.Max(UnlockedLevelId, levelId);
        }

        private void ResetCurrentLevel(int levelId)
        {
            SaveData.currentLevelId = levelId;
            SaveData.enterCount = 0;
            SaveData.foundAnswerIndices.Clear();
            SaveData.cachedLevelData = null;
        }

        /// <summary>只累加现有存档的次数，不设置关卡ID或初始化业务存档。</summary>
        public int RecordLevelEntry()
        {
            if (SaveData == null) return 1;
            SaveData.enterCount = SaveData.enterCount < int.MaxValue
                ? Math.Max(0, SaveData.enterCount) + 1 : int.MaxValue;
            return SaveData.enterCount;
        }

        /// <summary>保存当前关卡进度（答案 + 关卡数据快照）</summary>
        /// <param name="levelDataCache">关卡数据快照；传 null 表示不更新缓存，保留已有数据</param>
        public void SaveCurrentProgress(int levelId, List<int> foundAnswerIndices, TextLevelData levelDataCache)
        {
            if (SaveData == null || CurrentLevelId != levelId) return;
            SaveData.foundAnswerIndices = foundAnswerIndices;
            if (levelDataCache != null) SaveData.cachedLevelData = levelDataCache;
        }

        public bool TryCompleteLevel(int levelId, out bool firstClear)
        {
            firstClear = false;
            if (SaveData == null || CurrentLevelId != levelId || levelId > UnlockedLevelId) return false;

            firstClear = levelId == UnlockedLevelId;
            int nextLevelId = levelId + 1;
            ResetCurrentLevel(nextLevelId);
            if (firstClear) SaveData.unlockedLevelId = nextLevelId;
            return true;
        }

        /// <summary>获取当前关卡已找到的答案索引</summary>
        public List<int> GetFoundAnswers()
        {
            return SaveData?.foundAnswerIndices;
        }

        /// <summary>获取当前关卡的缓存关卡数据快照（可能为 null）</summary>
        public TextLevelData GetCachedLevelData()
        {
            var data = SaveData?.cachedLevelData;
            // 防御：JsonUtility 可能将 null 反序列化为无效空实例
            if (data != null && !data.IsValid())
                return null;
            return data;
        }
    }
}
