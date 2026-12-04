using System.Collections.Generic;
using GameLogic.GamePlay.CorePlay;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using TEngine;
using TMPro;
using UnityEngine;
using RTLTMPro;

namespace GameLogic
{
    /// <summary>
    /// CorePlay 的 Canvas UI 管理 —— 通过 IGamePlay 接口获取数据，不依赖具体实现
    /// </summary>
    [Window(UILayer.UI, location: "UICorePlay")]
    public class UICorePlay : UIWindow
    {
        private RTLTextMeshPro _levelNameText;

        // private RTLTextMeshPro _answerDisplayText;
        private RTLTextMeshPro _titleDesText;
        private RTLTextMeshPro _submitBtnText;

        private XYButton _submitButton;
        private bool _guideRequested;
        

        private float _resultTipDuration = 1f;

        private Transform _toastRoot;
        private RTLTextMeshPro _toastTmp;
        private float _resultTipTimer;
        private bool _isShowingTip;

        private const string MotivationAsset = "MotivationInstance";
        private Transform _motivationPos;
        private GameObject _motivationInstance;
        private RTLTextMeshPro _motivationText;
        private Animation _motivationAnimation;
        private float _motivationTimeRemaining;
        private int _lastObservedAnswerCount;
        private string _lastMotivationKey;
        private bool _motivationLoading;

        public bool IsShowingMotivation => _motivationInstance != null &&
            _motivationInstance.activeInHierarchy && _motivationTimeRemaining > 0f;
        
        private CorePlayLayoutWidget _layoutWidget;
        
        private CorePlayPropWidget _tipsPropWidget;

        private CorePlayPropWidget _resetPropWidget;
        
        //下一关道具
        private CorePlayPropWidget _nextPropWidget;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _levelNameText = FindChildComponent<RTLTextMeshPro>("Panel/TitleRoot/Titile");
            // _answerDisplayText = FindChildComponent<RTLTextMeshPro>("Answer");
            _titleDesText = FindChildComponent<RTLTextMeshPro>("Panel/TitleRoot/des");
            _submitBtnText = FindChildComponent<RTLTextMeshPro>("Panel/Buttom/SubmitBtn/m_text");
            _submitButton = CreateWidget<XYButton>("Panel/Buttom/SubmitBtn");
            _toastRoot = FindChildComponent<Transform>("Panel/Toast");
            _toastTmp = FindChildComponent<RTLTextMeshPro>("Panel/Toast/UIToastEffect/bg/m_text");
            _motivationPos = FindChildComponent<Transform>("Panel/Layout/MotivationPos");
            _layoutWidget = CreateWidget<CorePlayLayoutWidget>("Panel/Layout");
            _tipsPropWidget = CreateWidget<CorePlayPropWidget>("Panel/Buttom/Props/TipProp");
            _tipsPropWidget.OnInit(PropType.Tip);
            _resetPropWidget = CreateWidget<CorePlayPropWidget>("Panel/Buttom/Props/ResetProp");
            _resetPropWidget.OnInit(PropType.Reset);
            _nextPropWidget = CreateWidget<CorePlayPropWidget>("Panel/Buttom/Props/NextProp");
            _nextPropWidget.OnInit(PropType.Next);
            _submitButton.OnAddListener(OnSubmit);
        }
        
        // ================ 初始化 ================

        private void OnSubmit()
        {
            GameManager.Instance.CurrentView.OnSubmitClicked();
        }

        protected override void RegisterEvent()
        {
            base.RegisterEvent();
            AddUIEvent<bool, string, string>(EventDefine.Event_AnswerSubmitted, OnAnswerSubmitted);
            AddUIEvent<int>(EventDefine.Event_LevelCompleted, OnMotivationLevelCompleted);
            AddUIEvent(EventDefine.Event_PropResetDone, OnPropResetDone);
        }
        
        protected override void OnRefresh()
        {
            base.OnRefresh();
            _guideRequested = false;
            HideMotivation();
            _lastMotivationKey = null;
            _lastObservedAnswerCount = (GameManager.Instance.CurrentGamePlay as CorePlayGamePlay)?.FoundAnswerIndices.Count ?? 0;
            AdSystem.EnterPage(AdIds.Tip, AdIds.Next);
            _tipsPropWidget.Refresh();
            _resetPropWidget.Refresh();
            _nextPropWidget.Refresh();
            _toastRoot.gameObject.SetActive(false);

            GameEvent.Send(EventDefine.Event_UITopUpdate, new UITopData(showCoin: true, showBack: true));
            GameEvent.Send(EventDefine.Event_UITopCoinUpdate, PropDefine.CoinCount);
            // 更新 UI
            if (GameManager.Instance.CurrentGamePlay is CorePlayGamePlay corePlay)
            {
                _titleDesText.text = string.Format(LocalizationHelper.GetLocalText(LanguageKey.game_des), corePlay.GetRequiredAnswerCount());
            }
            RefreshText();
            _layoutWidget.Activate();
        }

        private void RefreshText()
        {
            _submitBtnText.text = LocalizationHelper.GetLocalText(LanguageKey.submit_btn);
            SetLevelName();
        }

        protected override void OnUpdate()
        {
            var manager = GameManager.Instance;
            if (!_guideRequested && !manager.FirstLevelGuideCompleted && !manager.IsLevelCompleted(1) &&
                manager.CurrentGamePlay is CorePlayGamePlay game && game.CurrentLevelId == 1 &&
                manager.CurrentView != null && manager.CurrentView.GuideReady)
            {
                _guideRequested = true;
                GameModule.UI.ShowUIAsync<UIGuide>(game, manager.CurrentView,
                    FindChildComponent<RectTransform>("Panel/Buttom/SubmitBtn"));
            }
            if (_isShowingTip)
            {
                _resultTipTimer -= Time.deltaTime;
                if (_resultTipTimer <= 0) HideResultTip();
            }
            if (_motivationTimeRemaining > 0f)
            {
                _motivationTimeRemaining -= Time.deltaTime;
                if (_motivationTimeRemaining <= 0f) HideMotivation();
            }
        }
        
        // ================ 关卡信息 ================

        /// <summary>获取当前关卡名称</summary>
        private string GetLevelName()
        {
            if (GameManager.Instance.CurrentGamePlay == null) return "";
            int level = GameManager.Instance.CurrentGamePlay.CurrentLevelId;
            return string.Format(LocalizationHelper.GetLocalText(LanguageKey.level_title), level, GameManager.Instance.CurrentGamePlay.CurrentLevelData.baseCharacter);
        }
        
        private void OnAnswerSubmitted(bool success, string answerCharacter, string message)
        {
            ShowSubmitResult(success, answerCharacter, message);
            // 完成时由统一通关事件展示，兼容下一关道具补齐答案的流程。
            if (success && GameManager.Instance.CurrentGamePlay is CorePlayGamePlay game && !game.IsLevelComplete())
                ShowMotivationForProgressAsync(game).Forget();
        }

        private void OnMotivationLevelCompleted(int levelId)
        {
            if (GameManager.Instance.CurrentGamePlay is CorePlayGamePlay game && game.CurrentLevelId == levelId)
                ShowMotivationForProgressAsync(game).Forget();
        }

        private async UniTask ShowMotivationForProgressAsync(CorePlayGamePlay game)
        {
            int foundCount = game.FoundAnswerIndices.Count;
            if (foundCount <= _lastObservedAnswerCount) return;
            _lastObservedAnswerCount = foundCount;
            var keys = CorePlayMotivationRules.GetKeys(foundCount, game.GetRequiredAnswerCount());
            if (keys == null) return;

            // 后续共用同一词库时，排除上一条，避免连续重复。
            int previousIndex = System.Array.IndexOf(keys, _lastMotivationKey);
            int index = Random.Range(0, keys.Length - (previousIndex >= 0 && keys.Length > 1 ? 1 : 0));
            if (previousIndex >= 0 && keys.Length > 1 && index >= previousIndex) index++;
            string key = keys[index];
            try
            {
                if (!await EnsureMotivationInstanceAsync()) return;
                _lastMotivationKey = key;
                _motivationText.text = LocalizationHelper.GetLocalText(key);
                _motivationInstance.SetActive(true);
                _motivationAnimation.Stop();
                var state = _motivationAnimation[MotivationAsset];
                state.wrapMode = WrapMode.Once;
                state.speed = 1f;
                state.time = 0f;
                _motivationAnimation.Play(MotivationAsset, PlayMode.StopAll);
                _motivationAnimation.Sample();
                _motivationTimeRemaining = state.length;
                AudioSystem.Instance.PlayAudio(AudioDefine.motivation_SFX);
            }
            catch (System.Exception error)
            {
                // 表现资源异常不能中断玩法层的通关与存档事件。
                HideMotivation();
                Log.Error("[UICorePlay] 激励展示失败: " + error);
            }
        }

        private async UniTask<bool> EnsureMotivationInstanceAsync()
        {
            if (_motivationInstance == null)
            {
                if (_motivationPos == null || _motivationLoading) return false;
                _motivationLoading = true;
                try
                {
                    _motivationInstance = await UIModule.Resource.LoadGameObjectAsync(MotivationAsset, _motivationPos);
                }
                finally
                {
                    _motivationLoading = false;
                }

                if (_motivationInstance == null) return false;
                _motivationInstance.SetActive(false);
                var rect = _motivationInstance.GetComponent<RectTransform>();
                rect.anchoredPosition3D = Vector3.zero;
                rect.localRotation = Quaternion.identity;
                rect.localScale = Vector3.one;
                _motivationText = _motivationInstance.transform.Find("bg/m_text").GetComponent<RTLTextMeshPro>();
                _motivationAnimation = _motivationInstance.GetComponent<Animation>();
                if (_motivationAnimation != null) _motivationAnimation.playAutomatically = false;
            }
            if (_motivationText != null && _motivationAnimation != null &&
                _motivationAnimation[MotivationAsset] != null) return true;
            Log.Error("[UICorePlay] MotivationInstance 缺少文字组件或同名动画。");
            return false;
        }

        private void HideMotivation()
        {
            _motivationTimeRemaining = 0f;
            if (_motivationAnimation != null) _motivationAnimation.Stop();
            if (_motivationInstance != null) _motivationInstance.SetActive(false);
        }

        /// <summary>重置道具使用完成</summary>
        private void OnPropResetDone()
        {
            
        }

        private void SetLevelName()
        {
            if (_levelNameText != null)
                _levelNameText.text = GetLevelName();
        }
        
        // ================ 提交结果 ================

        public void ShowSubmitResult(bool success, string answerCharacter, string message)
        {
            ShowResultTip(success, message);
        }

        private void ShowResultTip(bool success, string message)
        {
            if (_toastRoot == null || success) return;
            _toastRoot.gameObject.SetActive(false);
            _toastRoot.gameObject.SetActive(true);
            _toastTmp.text = message;
            _resultTipTimer = _resultTipDuration;
            _isShowingTip = true;
        }

        private void HideResultTip()
        {
            _isShowingTip = false;
            _toastRoot.gameObject.SetActive(false);
        }

        protected override void OnClose()
        {
            HideMotivation();
            AdSystem.ExitPage(AdIds.Tip, AdIds.Next);
            GameModule.UI.CloseUI<UIGuide>();
            base.OnClose();
        }

        // ================ 通关面板 ================
        
    }
}
