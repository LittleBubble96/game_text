using System.IO;
using GameLogic.GamePlay.CorePlay;
using TEngine;
using UnityEngine;
using WeChatWASM;

namespace GameLogic.Data
{
    /// <summary>
    /// 通用游戏缓存管理器 —— JSON 本地存储
    /// 统一管理关卡缓存、设置缓存、道具缓存。
    ///
    /// 使用示例：
    ///   var cache = new GameCacheManager();
    ///   cache.Load();
    ///   cache.GameSettings.language = "zh";                   // 改设置
    ///   cache.CorePlayRestore.SelectLevel(3);                 // 改关卡
    ///   cache.CacheData.gamePropData.tipCount = 5;            // 改道具
    ///   cache.Save();   // 一次性保存全部
    /// </summary>
    public class GameCacheManager
    {
        private const string LegacyLevelSaveFile = "coreplay_save.json";

        /// <summary>缓存数据容器</summary>
        public GameCacheData CacheData { get; private set; }

        /// <summary>关卡缓存操作</summary>
        public CorePlayRestore CorePlayRestore { get; private set; }
        
        private IReadCacheFileSystem _readCacheFileSystem;

        public GameCacheManager()
        {
            CacheData = new GameCacheData();
            CorePlayRestore = new CorePlayRestore();
            _readCacheFileSystem = GenerateFileSystem();
        }

        private IReadCacheFileSystem GenerateFileSystem()
        {
#if UNITY_EDITOR
            return new WindowReadCacheFileSystem();
#else
            return new WeChatReadCacheFileSystem();
#endif
        }
        

        /// <summary>
        /// 保存全部缓存到本地 JSON 文件。
        /// 调用前确保各子缓存已填充到 CacheData 中。
        /// </summary>
        public void Save()
        {
            // 将 CorePlayRestore 数据同步到 CacheData
            CacheData.corePlaySaveData = CorePlayRestore.SaveData;

            try
            {
                string json = JsonUtility.ToJson(CacheData, true);
                _readCacheFileSystem?.WriteCache(json);
            }
            catch (System.Exception e)
            {
                Log.Error($"[GameCache] 保存失败: {e.Message}");
            }
        }

        /// <summary>只更新内存计数，随原有存档流程保存。</summary>
        public int RecordLevelEntry() => CorePlayRestore.RecordLevelEntry();

        /// <summary>
        /// 从本地 JSON 文件加载全部缓存。
        /// 如果文件不存在或加载失败，自动初始化所有子缓存。
        /// </summary>
        public void Load()
        {
            try
            {
                string cacheJson = _readCacheFileSystem?.ReadCache();
                bool legacy = string.IsNullOrEmpty(cacheJson);
                if (legacy)
                {
                    InitAll();
                    string path = Path.Combine(Application.persistentDataPath, LegacyLevelSaveFile);
                    if (!File.Exists(path)) return;
                    CacheData.corePlaySaveData = JsonUtility.FromJson<CorePlaySaveData>(File.ReadAllText(path));
                }
                else
                {
                    CacheData = JsonUtility.FromJson<GameCacheData>(cacheJson) ?? new GameCacheData();
                }
                CacheData.InitAll();

                // JsonUtility 可能将 JSON null 反序列化为默认空实例，需做有效性校验
                ValidateCachedLevelData();

                int savedUnlock = CacheData.corePlaySaveData?.unlockedLevelId ?? 0;
                CorePlayRestore.LoadFromData(CacheData.corePlaySaveData);
                if (legacy || savedUnlock != CorePlayRestore.UnlockedLevelId) Save();
                Log.Info($"[GameCache] 缓存已加载: 关卡ID={CacheData.corePlaySaveData?.currentLevelId}");
            }
            catch (System.Exception e)
            {
                Log.Error($"[GameCache] 加载失败: {e.Message}");
                InitAll();
            }
        }

        /// <summary>保存初始数据，覆盖已有进度。</summary>
        public void Reset()
        {
            InitAll();
            Save();
        }

        /// <summary>初始化所有子缓存</summary>
        private void InitAll()
        {
            CacheData = new GameCacheData();
            CacheData.InitAll();
            CorePlayRestore.InitOrResetData();
        }

        /// <summary>
        /// 校验缓存中的关卡数据快照有效性。
        /// JsonUtility 反序列化时可能将 JSON null 创建为默认空实例
        /// （baseCharacter 为空），需做二次校验并修正为 null。
        /// </summary>
        private void ValidateCachedLevelData()
        {
            var cached = CacheData?.corePlaySaveData?.cachedLevelData;
            if (cached != null && !cached.IsValid())
            {
                Log.Warning("[GameCache] 检测到无效的缓存关卡数据，已重置为 null。");
                CacheData.corePlaySaveData.cachedLevelData = null;
            }
        }
    }
}
