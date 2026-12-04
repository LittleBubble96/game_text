using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameConfig;
using GameLogic.Data;
using GameLogic.GamePlay;
using GameLogic.GamePlay.CorePlay;
using GameLogic.GamePlay.CorePlay.View;
using GameLogic.View;
using TEngine;
using UnityEngine;
using UnityEngine.EventSystems;
using YooAsset;
using Object = UnityEngine.Object;

namespace GameLogic
{
    /// <summary>
    /// 游戏总管理器 —— 通过 IGamePlay 接口编排玩法，方便扩展
    /// </summary>
    public class GameManager : Singleton<GameManager>
    {
        private CorePlayView _corePlayView;
        // 仅持有资源引用，不提前实例化窗口，避免触发引导/结算的业务回调。
        private readonly Dictionary<string, AssetHandle> _uiPreloadHandles = new Dictionary<string, AssetHandle>();
        private bool _released;
        private const int FinishDelayMilliseconds = 700;
        private CancellationTokenSource _finishDelayCancellation;
        private readonly LevelCompletionReward _completionReward = new LevelCompletionReward();
        public int CompletionRewardVersion => _completionReward.Version;
        private bool _isStartingLevel;

        public Dictionary<int, int> GetCompletionRewards(int levelId, int version) =>
            _completionReward.GetRewards(levelId, version);

        public bool CanClaimDoubleReward(int levelId, int version) => _completionReward.CanClaim(levelId, version);
        public bool IsDoubleRewardClaimed(int levelId, int version) => _completionReward.HasClaimed(levelId, version);

        /// <summary>只由完整观看广告的结算回调调用，奖励使用通关时的快照。</summary>
        public bool TryClaimDoubleReward(int levelId, int version, bool adCompleted)
        {
            if (!_completionReward.TryClaim(levelId, version, adCompleted, out var rewards)) return false;
            PropDefine.AddLevelRewards(rewards, "level_reward_double_ad");
            return true;
        }

        // ================ 内部模块 ================

        private LevelDataConfigParse _levelConfig;
        private GameCacheManager _cacheManager;
        public bool FirstLevelGuideCompleted => _cacheManager?.CacheData?.firstLevelGuideCompleted ?? false;

        public void CompleteFirstLevelGuide()
        {
            if (_cacheManager?.CacheData == null) return;
            _cacheManager.CacheData.firstLevelGuideCompleted = true;
            _cacheManager.Save();
        }

        /// <summary>当前玩法（通过接口暴露，扩展时替换实现即可）</summary>
        public IGamePlay CurrentGamePlay { get; private set; }
        
        //当前视图
        public CorePlayView CurrentView => _corePlayView;

        // CorePlay 专用引用（存档/恢复等类型相关操作）
        private CorePlayGamePlay _corePlayGamePlay;

        // ================ Unity 生命周期 ================

        protected override void OnInit()
        {
            base.OnInit();
            CreateAppPauseBridge();
        }
        
        
        public async UniTask InitMgr()
        {
            await InitModules();
            _cacheManager?.Load();

            // 从缓存同步初始关卡ID到 gameplay（避免 _currentLevelId 长期为 -1）
            int savedLevel = _cacheManager.CorePlayRestore.CurrentLevelId;
            _corePlayGamePlay?.InitLevelId(savedLevel);
            PreloadGameplayUI(savedLevel);
            var initialLevel = _cacheManager.CorePlayRestore.GetCachedLevelData() ??
                _levelConfig.GetLevelDataByLevelId(savedLevel) ?? _levelConfig.GetLevelDataByLevelId(1);
            if (initialLevel != null)
            {
                // Loading 阶段读取首关分片并预热答案槽。
                await UniTask.WhenAll(_levelConfig.GetGraphicDataAsync(initialLevel.baseCharacter),
                    GameSlotView.PrewarmAsync(initialLevel));
            }
        }

        private void PreloadUIAsset(string location)
        {
            if (_released) return;
            if (_uiPreloadHandles.TryGetValue(location, out var existing))
            {
                if (existing.Status != EOperationStatus.Failed) return;
                existing.Dispose();
                _uiPreloadHandles.Remove(location);
            }
            try
            {
                _uiPreloadHandles.Add(location, GameModule.Resource.LoadAssetAsyncHandle<GameObject>(location));
            }
            catch (Exception exception)
            {
                // 预加载是可选优化；失败时仍由正式打开窗口的流程加载。
                Log.Warning($"[GameManager] UI 预加载未启动: {location}, {exception.Message}");
            }
        }

        private void PreloadGameplayUI(int levelId)
        {
            PreloadUIAsset("UICorePlay");
            PreloadUIAsset("GameViewRoot");
            if (levelId == 1 && !FirstLevelGuideCompleted && !IsLevelCompleted(1)) PreloadUIAsset("UIGuide");
        }

        /// <summary>首页就绪后预读结算资源，不阻塞启动，也不触发结算埋点或奖励逻辑。</summary>
        public void PreloadFinishUI() => PreloadUIAsset("UIFinish");

        /// <summary>创建 MonoBehaviour 桥接，监听 Unity OnApplicationPause 并转发</summary>
        private void CreateAppPauseBridge()
        {
            var go = new GameObject("[GameManagerBridge]");
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            var bridge = go.AddComponent<AppPauseBridge>();
            bridge.OnAppPause += HandleAppPause;
            bridge.OnAppQuit += HandleAppQuit;
        }

        private void HandleAppPause(bool pauseStatus)
        {
            BiMgr.SetPaused(pauseStatus);
            if (pauseStatus)
            {
                SaveGameProgress();
            }
        }

        private void HandleAppQuit()
        {
            SaveGameProgress();
        }

        /// <summary>Monobehaviour 桥接：将 Unity OnApplicationPause / OnApplicationQuit 转发给 GameManager</summary>
        private class AppPauseBridge : MonoBehaviour
        {
            public event Action<bool> OnAppPause;
            public event Action OnAppQuit;

            private void OnApplicationQuit()
            {
                OnAppQuit?.Invoke();
            }

            private void OnApplicationPause(bool pauseStatus)
            {
                OnAppPause?.Invoke(pauseStatus);
            }
        }
        
        // ================ 初始化 ================

        private async UniTask InitModules()
        {
            _levelConfig = new LevelDataConfigParse();
            await _levelConfig.LoadAllLevels();

            _cacheManager = new GameCacheManager();

            _corePlayGamePlay = new CorePlayGamePlay();
            _corePlayGamePlay.Initialize(_levelConfig);
            _corePlayGamePlay.OnAnswerSubmitted += HandleAnswerSubmitted;
            CurrentGamePlay = _corePlayGamePlay;

            // 预加载笔画材质模板（loading 阶段异步，避免运行时 Draw 卡帧 + shader 随资源进包）
            await DrawCharacter.PreloadStrokeMaterialAsync();

            // 绑定全局通关事件 → 自动存档 + 弹出结算
            GameEvent.AddEventListener<int>(EventDefine.Event_LevelCompleted, OnLevelCompleted);

            Log.Info("[GameManager] 所有模块初始化完成");
        }

        // ================ 启动玩法 ================

        public async UniTask StartGame()
        {
            int levelId = HomeLevelId;
            if (levelId == 0)
            {
                GameModule.UI.ShowUIAsync<UISelectLevel>();
                return;
            }

            await StartCorePlay(levelId, "home");
        }

        public UniTask StartSelectedLevel(int levelId, bool random) => StartCorePlay(levelId, random ? "random" : "select");

        private async UniTask StartCorePlay(int levelId, string entry)
        {
            if (_isStartingLevel || !IsLevelUnlocked(levelId)) return;
            _isStartingLevel = true;
            try
            {
                if (levelId <= 10 && !IsLevelCompleted(levelId)) GameSDK.SDK.LoadRecommend();
                PreloadGameplayUI(levelId);
                PreloadFinishUI();

                if (_corePlayView == null) _corePlayView = await GenerateCorePlayViewAsync();
                _corePlayView.Initialize(CurrentGamePlay, _levelConfig);
                _corePlayView.OnEnterGameAnim();
                if (!TryLoadPlayableLevel(levelId, entry)) return;

                Log.Info($"[GameManager] CorePlay 启动，当前关卡: {levelId}");
                GameModule.UI.ShowUIAsync<UICorePlay>();
                GameModule.UI.CloseUI<UISelectLevel>();
                GameModule.UI.CloseUI<UIFinish>();
                GameModule.UI.CloseUI<UIHome>();
            }
            finally
            {
                _isStartingLevel = false;
            }
        }

        private bool TryLoadPlayableLevel(int levelId, string entry)
        {
            if (!_corePlayGamePlay.BeginLevel(levelId, _cacheManager.CorePlayRestore, entry)) return false;
            if (!_corePlayGamePlay.IsGameOver()) SaveGameProgress();
            return true;
        }
        
        private async UniTask<CorePlayView> GenerateCorePlayViewAsync()
        {
            GameObject viewGo = new GameObject("CorePlayView");
            viewGo.transform.position = Vector3.zero;
            viewGo.transform.localScale = Vector3.one;
            var view = viewGo.AddComponent<CorePlayView>();
            await view.OnCreateAsync();
            return view;
        }

        // ================ 通关处理 ================
        private void OnLevelCompleted(int levelId)
        {
            var restore = _cacheManager.CorePlayRestore;
            if (!restore.TryCompleteLevel(levelId, out bool firstClear)) return;

            var rewards = firstClear ? GetLevelRewardMap(levelId) : null;
            _completionReward.Begin(levelId, rewards);

            string contentVersion = firstClear && levelId == _levelConfig.MaxLevelId
                ? Application.version + ":" + levelId : null;
            var cache = _cacheManager.CacheData;
            bool reportAllCompleted = contentVersion != null && cache.biAllLevelsCompletedVersion != contentVersion;
            if (reportAllCompleted) cache.biAllLevelsCompletedVersion = contentVersion;

            // 当前关、解锁进度与首通奖励一起写入缓存，随后展示结算。
            PropDefine.AddLevelRewards(rewards, "level_reward");
            if (firstClear) GameSDK.SDK.UploadCompletedLevel(levelId);
            if (reportAllCompleted) BiMgr.AllLevelsCompleted(levelId, contentVersion);

            Log.Info($"[GameManager] 游戏通关! 关卡: {levelId}");
            ShowFinishAfterAnimationAsync(levelId, firstClear).Forget();
        }

        private async UniTask ShowFinishAfterAnimationAsync(int levelId, bool firstClear)
        {
            if (_finishDelayCancellation != null) return;
            var cancellation = _finishDelayCancellation = new CancellationTokenSource();
            var eventSystem = EventSystem.current;
            bool restoreEventSystem = eventSystem != null && eventSystem.enabled;
            using (UIInteractionLock.Acquire())
            {
                // 同时拦截普通 Button 等未接入交互锁的 UI 输入。
                if (restoreEventSystem) eventSystem.enabled = false;
                try
                {
                    await UniTask.Delay(FinishDelayMilliseconds, ignoreTimeScale: true,
                        cancellationToken: cancellation.Token);
                    var coreUI = await GameModule.UI.GetUIAsyncAwait<UICorePlay>(cancellation.Token);
                    // 尚未加载完成、没有播放激励时，直接进入结算。
                    if (coreUI != null && coreUI.IsShowingMotivation)
                        await UniTask.WaitUntil(() => !coreUI.IsShowingMotivation,
                            cancellationToken: cancellation.Token);
                    await GameModule.UI.ShowUIAsyncAwait<UIFinish>(levelId, firstClear);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    // 返回主页或释放管理器时取消等待，不再弹出旧关卡结算。
                }
                finally
                {
                    if (restoreEventSystem && eventSystem != null) eventSystem.enabled = true;
                    if (ReferenceEquals(_finishDelayCancellation, cancellation))
                        _finishDelayCancellation = null;
                    cancellation.Dispose();
                }
            }
        }

        /// <summary>查询关卡奖励映射（itemId -> 数量），无奖励返回 null</summary>
        private static Dictionary<int, int> GetLevelRewardMap(int levelId)
        {
            var tbLevel = ConfigSystem.Instance.Tables.TbLevel;
            if (tbLevel == null || !tbLevel.DataMap.TryGetValue(levelId, out var confLevel))
                return null;

            int rewardId = confLevel.RewardId;
            if (rewardId <= 0) return null;

            var confReward = ConfigSystem.Instance.Tables.TbReward?.GetOrDefault(rewardId);
            if (confReward?.Rewards == null || confReward.Rewards.Count == 0) return null;

            var rewards = new Dictionary<int, int>();
            foreach (var reward in confReward.Rewards)
            {
                if (reward.Value <= 0) continue;
                if (reward.Key is ItemId.Coin or ItemId.TipProp or ItemId.ResetProp or ItemId.NextProp)
                    rewards.Add(reward.Key, reward.Value);
                else
                    Log.Error($"[GameManager] 关卡 {levelId} 的奖励道具 {reward.Key} 尚未支持发放");
            }
            return rewards;
        }

        /// <summary>加载下一关</summary>
        public void LoadNextCorePlayLevel()
        {
            int nextLevelId = CurrentGamePlay.CurrentLevelId + 1;
            if (IsLevelUnlocked(nextLevelId) && TryLoadPlayableLevel(nextLevelId, "next"))
                GameModule.UI.ShowUIAsync<UICorePlay>();
        }

        /// <summary>返回主界面</summary>
        public void ReturnToHome()
        {
            _finishDelayCancellation?.Cancel();
            BiMgr.LeaveLevelForHome(_corePlayGamePlay.FoundAnswerIndices.Count);
            SaveGameProgress();
            _corePlayView?.ClearAllHighlights();
            _corePlayView?.OnEndGameAnim();
            CurrentGamePlay?.EndGame();
            
            GameModule.UI.CloseUI<UICorePlay>();
            GameModule.UI.CloseUI<UIFinish>();
            GameModule.UI.CloseUI<UISelectLevel>();
            GameModule.UI.ShowUIAsync<UIHome>();
            
            Log.Info("[GameManager] 返回主界面");
        }

        // ================ 存档管理 ================

        private void HandleAnswerSubmitted(bool success, string answerCharacter, string message)
        {
            // 新答案立即落盘，不依赖退出/暂停回调；最后一个答案由通关流程推进并保存。
            if (!success || _corePlayGamePlay == null || _corePlayGamePlay.IsLevelComplete()) return;
            SaveGameProgress();
        }

        public void SaveGameProgress()
        {
            if (_corePlayGamePlay == null || _cacheManager == null) return;

            _corePlayGamePlay.ApplyToRestore(_cacheManager.CorePlayRestore);
            _cacheManager.Save();
        }

        /// <summary>GM 跳关：只更新玩法数据和关卡存档，保留 UI 及其他存档。</summary>
        public bool TrySetCorePlayLevel(int levelId, bool overwriteUnlockedLevel = false)
        {
            if (_corePlayGamePlay == null || _cacheManager == null)
            {
                Log.Warning("[GameManager] 跳关失败：玩法或存档尚未初始化");
                return false;
            }

            if (!_corePlayGamePlay.TrySetLevelData(levelId)) return false;

            _cacheManager.CorePlayRestore.JumpToLevel(levelId, overwriteUnlockedLevel);
            _cacheManager.Save();
            return true;
        }

        public void ResetProgress()
        {
            _cacheManager.Reset();
            TryLoadPlayableLevel(1, "reset");
            _corePlayView?.ClearAllHighlights();
        }

        protected override void OnRelease()
        {
            _released = true;
            if (_corePlayGamePlay != null)
                _corePlayGamePlay.OnAnswerSubmitted -= HandleAnswerSubmitted;
            foreach (var handle in _uiPreloadHandles.Values) handle.Dispose();
            _uiPreloadHandles.Clear();
            _finishDelayCancellation?.Cancel();
            _levelConfig?.ReleaseGraphicCache();
            base.OnRelease();
        }

        // ================ 公共接口 ================

        public LevelDataConfigParse LevelConfig => _levelConfig;
        public GameCacheManager CacheManager => _cacheManager;
        public int UnlockedLevelId => _cacheManager?.CorePlayRestore.UnlockedLevelId ?? 1;
        public bool IsLevelCompleted(int levelId) => levelId > 0 && levelId < UnlockedLevelId;

        public bool IsLevelUnlocked(int levelId) => levelId > 0 && levelId <= UnlockedLevelId &&
            _levelConfig?.GetLevelDataByLevelId(levelId)?.IsValid() == true;

        public int HomeLevelId
        {
            get
            {
                int current = _cacheManager?.CorePlayRestore.CurrentLevelId ?? 1;
                if (IsLevelUnlocked(current)) return current;
                return IsLevelUnlocked(UnlockedLevelId) ? UnlockedLevelId : 0;
            }
        }
    }
}
