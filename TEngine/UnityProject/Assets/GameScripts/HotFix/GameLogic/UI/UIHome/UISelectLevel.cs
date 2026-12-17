using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using RTLTMPro;
using TEngine;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [Window(UILayer.Top, location: "UISelectLevel")]
    public sealed class UISelectLevel : UIWindow
    {
        private const int PageSize = 20;
        private const string LockedSpriteAddress = "Common_select_level_locked";
        private const string ShowAnimation = "Ui_SettingShow";
        private const string HideAnimation = "Ui_SettingHide";

        private readonly List<int> _levelIds = new List<int>();
        private readonly List<SelectLevelItemWidget> _items = new List<SelectLevelItemWidget>(PageSize);
        private Animation _animation;
        private Sprite _lockedSprite;
        private XYButton _closeButton;
        private XYButton _outsideButton;
        private XYButton _previousButton;
        private XYButton _nextButton;
        private XYButton _randomButton;
        private XYButton _enterButton;
        private RTLTextMeshPro _pageText;
        private RTLTextMeshPro _titleText;
        private RTLTextMeshPro _randomText;
        private RTLTextMeshPro _enterText;
        private int _page;
        private int _unlockedCount;
        private int _selectedLevelId;
        private bool _entering;

        protected override void ScriptGenerator()
        {
            base.ScriptGenerator();
            _animation = transform.GetComponent<Animation>();
            var grid = FindChildComponent<GridLayoutGroup>("Panel/PanelGrid");
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;
            var template = grid.transform.Find("SelectLevelItem").gameObject;
            template.SetActive(false);
            for (int i = 0; i < PageSize; i++)
            {
                var item = CreateWidgetByPrefab<SelectLevelItemWidget>(template, grid.transform, false);
                item.SetSelectAction(SelectLevel);
                _items.Add(item);
            }

            _closeButton = CreateWidget<XYButton>("Panel/Close");
            _outsideButton = CreateWidget<XYButton>("closeBtn");
            _previousButton = CreateWidget<XYButton>("Panel/pageRoot/m_backBtn");
            _nextButton = CreateWidget<XYButton>("Panel/pageRoot/m_frontBtn");
            _randomButton = CreateWidget<XYButton>("Panel/ButtonRandom");
            _enterButton = CreateWidget<XYButton>("Panel/ButtonNext");
            _pageText = FindChildComponent<RTLTextMeshPro>("Panel/pageRoot/m_levelText");
            _titleText = FindChildComponent<RTLTextMeshPro>("Panel/TitleBar/Text");
            _randomText = FindChildComponent<RTLTextMeshPro>("Panel/ButtonRandom/Text");
            _enterText = FindChildComponent<RTLTextMeshPro>("Panel/ButtonNext/Text");

            _closeButton.OnAddListener(ClosePicker);
            _outsideButton.OnAddListener(ClosePicker);
            _previousButton.OnAddListener(() => TurnPage(-1));
            _nextButton.OnAddListener(() => TurnPage(1));
            _randomButton.OnAddListener(PlayRandomLevel);
            _enterButton.OnAddListener(() => EnterLevelAsync(_selectedLevelId, false).Forget());
        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            var manager = GameManager.Instance;
            _levelIds.Clear();
            var levelConfig = manager.LevelConfig;
            if (levelConfig?.LevelIdToNameMap != null)
            {
                foreach (int id in levelConfig.LevelIdToNameMap.Keys)
                    if (levelConfig.GetLevelDataByLevelId(id)?.IsValid() == true) _levelIds.Add(id);
                _levelIds.Sort();
            }

            int unlockedLevelId = manager.UnlockedLevelId;
            _unlockedCount = _levelIds.FindLastIndex(id => id <= unlockedLevelId) + 1;
            int selectedIndex = _levelIds.BinarySearch(manager.HomeLevelId);
            if (selectedIndex < 0) selectedIndex = _unlockedCount - 1;
            _page = Math.Max(0, selectedIndex) / PageSize;
            _selectedLevelId = selectedIndex >= 0 ? _levelIds[selectedIndex] : 0;
            _entering = false;
            RefreshPage();
            GameEvent.Send(EventDefine.Event_UITopCoinSuppression, true);
            if (_lockedSprite == null) LoadLockedSpriteAsync(OpenVersion, CloseToken).Forget();
        }

        protected override void OnInAnimation()
        {
            _animation.PlayAnimWithDelayAnimLen(ShowAnimation, CompleteInAnimation, CloseToken).Forget();
        }

        protected override void OnOutAnimation()
        {
            _animation.PlayAnimWithDelayAnimLen(HideAnimation, CompleteOutAnimation, CloseToken).Forget();
        }

        internal override void OnLanguageChanged()
        {
            base.OnLanguageChanged();
            RefreshText();
        }

        protected override void OnClose()
        {
            GameEvent.Send(EventDefine.Event_UITopCoinSuppression, false);
            base.OnClose();
        }

        protected override void OnDestroy()
        {
            if (_lockedSprite != null) GameModule.Resource.UnloadAsset(_lockedSprite);
            _lockedSprite = null;
            base.OnDestroy();
        }

        private async UniTask LoadLockedSpriteAsync(int version, CancellationToken cancellationToken)
        {
            try
            {
                var sprite = await GameModule.Resource.LoadAssetAsync<Sprite>(LockedSpriteAddress, cancellationToken);
                if (sprite == null) return;
                if (!IsOpen || version != OpenVersion || cancellationToken.IsCancellationRequested)
                {
                    GameModule.Resource.UnloadAsset(sprite);
                    return;
                }
                _lockedSprite = sprite;
                RefreshPage();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }

        private void RefreshPage()
        {
            int start = _page * PageSize;
            int end = Math.Min(start + PageSize, _levelIds.Count);
            var manager = GameManager.Instance;
            for (int i = 0; i < _items.Count; i++)
            {
                int index = start + i;
                var item = _items[i];
                if (index >= end)
                {
                    item.Visible = false;
                    continue;
                }

                int id = _levelIds[index];
                string character = manager.LevelConfig.GetLevelDataByLevelId(id)?.baseCharacter;
                item.RefreshLevel(id, character, index < _unlockedCount, manager.IsLevelCompleted(id),
                    id == _selectedLevelId, _lockedSprite);
                item.Visible = true;
            }

            _pageText.text = start < end ? $"{_levelIds[start]}-{_levelIds[end - 1]}" : string.Empty;
            _previousButton.Interactable = !_entering && _page > 0;
            _nextButton.Interactable = !_entering && end < _levelIds.Count;
            _randomButton.Interactable = !_entering && _unlockedCount > 0;
            _enterButton.Interactable = !_entering && _selectedLevelId > 0;
            _closeButton.Interactable = !_entering;
            _outsideButton.Interactable = !_entering;
            RefreshText();
        }

        private void RefreshText()
        {
            _titleText.text = LocalizationHelper.GetLocalText(LanguageKey.select_level_title);
            _randomText.text = LocalizationHelper.GetLocalText(LanguageKey.select_level_random_btn);
            _enterText.text = _selectedLevelId > 0
                ? string.Format(LocalizationHelper.GetLocalText(LanguageKey.select_level_enter_with_id), _selectedLevelId)
                : LocalizationHelper.GetLocalText(LanguageKey.select_level_enter_btn);
        }

        private void TurnPage(int delta)
        {
            int next = _page + delta;
            if (_entering || next < 0 || next * PageSize >= _levelIds.Count) return;
            _page = next;
            _selectedLevelId = 0;
            RefreshPage();
        }

        private void SelectLevel(int levelId)
        {
            if (_entering || !GameManager.Instance.IsLevelUnlocked(levelId)) return;
            _selectedLevelId = levelId;
            RefreshPage();
        }

        private void PlayRandomLevel()
        {
            if (_entering || _unlockedCount == 0) return;
            int index = UnityEngine.Random.Range(0, _unlockedCount);
            EnterLevelAsync(_levelIds[index], true).Forget();
        }

        private async UniTask EnterLevelAsync(int levelId, bool random)
        {
            var manager = GameManager.Instance;
            if (_entering || !manager.IsLevelUnlocked(levelId)) return;
            _entering = true;
            int version = OpenVersion;
            RefreshPage();
            try
            {
                BiMgr.PlayFromLevelPicker(levelId, manager.UnlockedLevelId, random);
                await manager.StartSelectedLevel(levelId, random);
            }
            finally
            {
                if (IsOpen && version == OpenVersion)
                {
                    _entering = false;
                    RefreshPage();
                }
            }
        }

        private void ClosePicker()
        {
            if (!_entering) Hide();
        }
    }

    internal sealed class SelectLevelItemWidget : UIWidget
    {
        private Image _background;
        private Sprite _unlockedSprite;
        private Color _backgroundColor;
        private RTLTextMeshPro _characterText;
        private RTLTextMeshPro _levelNumberText;
        private GameObject _completed;
        private GameObject _locked;
        private GameObject _selection;
        private XYButton _button;
        private Action<int> _onSelect;
        private int _levelId;

        protected override void OnCreate()
        {
            base.OnCreate();
            _background = FindChildComponent<Image>("Bg");
            _unlockedSprite = _background.sprite;
            _backgroundColor = _background.color;
            _characterText = FindChildComponent<RTLTextMeshPro>("Bg/m_levelText");
            _levelNumberText = FindChildComponent<RTLTextMeshPro>("Bg/m_levelNumText");
            _completed = FindChild("Bg/completeRoot").gameObject;
            _locked = FindChild("Bg/lockRoot").gameObject;
            _selection = FindChild("Bg/select").gameObject;
            _button = CreateWidget<XYButton>("Btn");
            _button.OnAddListener(() => _onSelect?.Invoke(_levelId));
        }

        public void SetSelectAction(Action<int> onSelect) => _onSelect = onSelect;

        public void RefreshLevel(int levelId, string character, bool unlocked, bool completed, bool selected,
            Sprite lockedSprite)
        {
            _levelId = levelId;
            _characterText.text = character ?? string.Empty;
            _levelNumberText.text = levelId.ToString();
            _background.sprite = unlocked || lockedSprite == null ? _unlockedSprite : lockedSprite;
            _background.color = unlocked || lockedSprite != null ? _backgroundColor : _backgroundColor * Color.gray;
            _completed.SetActive(completed);
            _locked.SetActive(!unlocked);
            _selection.SetActive(selected);
            _button.Interactable = unlocked;
        }
    }
}
