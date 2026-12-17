using GameSDK;
using GameLogic.Localization;
using RTLTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [Window(UILayer.UI, location: "UIGameOther")]
    public sealed class UIGameOther : UIWindow
    {
        // 未指定图标地址时，使用模板直接引用的 Common 图集图标。
        private static readonly (string TitleKey, string DescriptionKey, string AppId, string IconAddress)[] Games =
        {
            (LanguageKey.more_games_sudoku, LanguageKey.more_games_sudoku_desc, "wxec98a07840b3b67e", null)
        };

        private ScrollRect _scroll;
        private RTLTextMeshPro _title;
        private readonly (RTLTextMeshPro Name, RTLTextMeshPro Description, RTLTextMeshPro Play)[] _labels =
            new (RTLTextMeshPro, RTLTextMeshPro, RTLTextMeshPro)[Games.Length];

        protected override void OnCreate()
        {
            base.OnCreate();
            CreateWidget<XYButton>("panelRoot/m_btnClose").OnAddListener(Hide);
            _title = FindChildComponent<RTLTextMeshPro>("panelRoot/titleRoot/m_title");
            _scroll = FindChildComponent<ScrollRect>("panelRoot/m_listRoot");
            var template = FindChild(_scroll.content, "m_itemRoot").gameObject;
            template.SetActive(false);
            for (int i = 0; i < Games.Length; i++)
            {
                var game = Games[i];
                var item = Object.Instantiate(template, _scroll.content).transform;
                _labels[i] = (
                    FindChildComponent<RTLTextMeshPro>(item, "infoRoot/m_name"),
                    FindChildComponent<RTLTextMeshPro>(item, "infoRoot/m_description"),
                    FindChildComponent<RTLTextMeshPro>(item, "m_btnPlay/m_label"));
                if (!string.IsNullOrEmpty(game.IconAddress))
                {
                    var icon = FindChildComponent<Image>(item, "m_icon");
                    icon.sprite = null;
                    icon.SetSprite(game.IconAddress, cancellationToken: CloseToken);
                }
                CreateWidget<XYButton>(item, "m_btnPlay").OnAddListener(() => SDK.NavigateToMiniGame(game.AppId));
                item.gameObject.SetActive(true);
            }
        }

        internal override void OnLanguageChanged() => RefreshLabels();

        private void RefreshLabels()
        {
            _title.text = LocalizationHelper.GetLocalText(LanguageKey.home_more_games);
            for (int i = 0; i < Games.Length; i++)
            {
                _labels[i].Name.text = LocalizationHelper.GetLocalText(Games[i].TitleKey);
                _labels[i].Description.text = LocalizationHelper.GetLocalText(Games[i].DescriptionKey);
                _labels[i].Play.text = LocalizationHelper.GetLocalText(LanguageKey.more_games_play);
            }
        }

        protected override void OnRefresh()
        {
            base.OnRefresh();
            RefreshLabels();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);
            _scroll.StopMovement();
            _scroll.verticalNormalizedPosition = 1f;
        }
    }
}
