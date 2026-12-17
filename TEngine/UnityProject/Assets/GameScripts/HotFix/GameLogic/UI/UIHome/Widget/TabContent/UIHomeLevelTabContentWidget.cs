using GameSDK;
using Cysharp.Threading.Tasks;
using GameLogic.Localization;
using RTLTMPro;
using TEngine;

namespace GameLogic.UI
{
    public class UIHomeLevelTabContentWidget : UIWidget
    {
        private XYButton _playBtn;
        private XYButton _selectLevelBtn;
        private XYButton _gameCenterBtn;
        private XYButton _shareBtn;
        private XYButton _settingBtn;
        private RTLTextMeshPro _playBtnName;
        private RTLTextMeshPro _selectLevelBtnName;
        private RTLTextMeshPro _levelNumberText;
        private RTLTextMeshPro _gameCenterText;
        private RTLTextMeshPro _shareText;
        private RTLTextMeshPro _settingText;
        private RTLTextMeshPro _moreGamesText;

        protected override void OnCreate()
        {
            base.OnCreate();
            _playBtn = CreateWidget<XYButton>("m_btnStartLevel");
            _selectLevelBtn = CreateWidget<XYButton>("m_btnSelectLevel");
            _gameCenterBtn = CreateWidget<XYButton>("rightActivity/gameCenter");
            _shareBtn = CreateWidget<XYButton>("rightActivity/share");
            _settingBtn = CreateWidget<XYButton>("rightActivity/setting");
            CreateWidget<XYButton>("leftActivity/m_btnGameOther").OnAddListener(OnGameOther);
            _playBtnName = FindChildComponent<RTLTextMeshPro>("m_btnStartLevel/m_btnName");
            _selectLevelBtnName = FindChildComponent<RTLTextMeshPro>("m_btnSelectLevel/bg/m_btnName");
            _levelNumberText = FindChildComponent<RTLTextMeshPro>("m_btnSelectLevel/titleBg/Titile");
            _gameCenterText = FindChildComponent<RTLTextMeshPro>("rightActivity/gameCenter/root/m_text");
            _shareText = FindChildComponent<RTLTextMeshPro>("rightActivity/share/root/m_text");
            _settingText = FindChildComponent<RTLTextMeshPro>("rightActivity/setting/root/m_text");
            _moreGamesText = FindChildComponent<RTLTextMeshPro>("leftActivity/m_btnGameOther/entryRoot/m_title");
            _playBtn.OnAddListener(OnStartLevel);
            _selectLevelBtn.OnAddListener(OnSelectLevel);
            _gameCenterBtn.OnAddListener(OnGameCenterBtn);
            _shareBtn.OnAddListener(OnShare);
            _settingBtn.OnAddListener(OnSetting);

        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            RefreshLevelInfo();
        }

        internal void RefreshLevelInfo()
        {
            RefreshText();
            EnableBtn(true);
        }

        protected override void OnSetVisible(bool visible)
        {
            base.OnSetVisible(visible);
            // Tab 复用时不会再次调用 OnRefresh，切回关卡页需要主动刷新。
            if (visible && IsPrepare) RefreshLevelInfo();
        }

        internal override void OnLanguageChanged()
        {
            base.OnLanguageChanged();
            RefreshText();
        }

        private void RefreshText()
        {
            _playBtnName.text = LocalizationHelper.GetLocalText(LanguageKey.start_game_btn);
            _selectLevelBtnName.text = LocalizationHelper.GetLocalText(LanguageKey.select_level_btn);
            int levelId = GameManager.Instance.HomeLevelId;
            _levelNumberText.text = levelId > 0
                ? string.Format(LocalizationHelper.GetLocalText(LanguageKey.home_level_number), levelId)
                : LocalizationHelper.GetLocalText(LanguageKey.home_all_levels_complete);
            _gameCenterText.text = LocalizationHelper.GetLocalText(LanguageKey.home_social);
            _shareText.text = LocalizationHelper.GetLocalText(LanguageKey.home_share);
            _moreGamesText.text = LocalizationHelper.GetLocalText(LanguageKey.home_more_games);
            _settingText.text = LocalizationHelper.GetLocalText(LanguageKey.home_setting);
        }


        private void EnableBtn(bool enable)
        {
            _playBtn.Enable = enable;
        }

        private void OnStartLevel()
        {
            BiMgr.HomeAction("start", GetHomeLevelId());
            StartGameAsync().Forget();
        }

        private async UniTask StartGameAsync()
        {
            EnableBtn(false);
            try { await GameManager.Instance.StartGame(); }
            finally { if (gameObject != null) EnableBtn(true); }
        }

        private void OnSelectLevel()
        {
            BiMgr.HomeAction("select_level", GetHomeLevelId());
            GameModule.UI.ShowUIAsync<UISelectLevel>();
        }

        private void OnGameOther()
        {
            GameModule.UI.ShowUIAsync<UIGameOther>();
        }

        private void OnGameCenterBtn()
        {
            BiMgr.HomeAction("game_club", GetHomeLevelId());
            SDK.OpenGameClub();
        }
        
        private void OnShare()
        {
            BiMgr.HomeAction("share", GetHomeLevelId());
            BiMgr.ShareClicked("home");
            SDK.ShareAppMessage("考考你的眼力！一个汉字里还能找出多少字？一起来试试！");
        }
        
        private void OnSetting()
        {
            BiMgr.HomeAction("setting", GetHomeLevelId());
            GameModule.UI.ShowUIAsync<UISetting>();
        }

        private int GetHomeLevelId()
        {
            var manager = GameManager.Instance;
            int levelId = manager.HomeLevelId;
            return levelId > 0 ? levelId : manager.LevelConfig?.MaxLevelId ?? 0;
        }

    }
}
