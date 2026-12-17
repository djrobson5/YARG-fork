using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Gameplay.Player;
using YARG.Gameplay.Visuals;

namespace YARG.Gameplay.HUD
{
    public class TrackViewManager : GameplayBehaviour
    {
        [Header("Prefabs")]
        [SerializeField]
        private GameObject _trackViewPrefab;
        [SerializeField]
        private GameObject _vocalHudPrefab;
        [SerializeField]
        private HighwayCameraRendering _highwayCameraRendering;

        [Header("References")]
        [SerializeField]
        private RectTransform _vocalImage;
        [SerializeField]
        private Transform _vocalHudParent;

        private readonly List<TrackView> _trackViews = new();

        private DraggableHudElement _vocalDraggable;

        public TrackView CreateTrackView()
        {
            // Create a track view
            var trackView = Instantiate(_trackViewPrefab, transform).GetComponent<TrackView>();
            trackView.Initialize(_highwayCameraRendering);
            _trackViews.Add(trackView);
            return trackView;
        }

        protected override void GameplayAwake()
        {
            _vocalDraggable = _vocalImage.GetComponent<DraggableHudElement>();
            if (_vocalDraggable != null)
            {
                _vocalDraggable.PositionChanged += OnVocalDraggablePositionChanged;
            }
        }

        protected override void OnChartLoaded(SongChart chart)
        {
            if (_vocalDraggable == null)
            {
                return;
            }

            // Without a singer there is no vocal track to move, so take its (empty) area
            // out of HUD editing
            bool hasVocals = GameManager.YargPlayers
                .Any(player => !player.SittingOut &&
                    player.Profile.GameMode is GameMode.Vocals or GameMode.PartyVocals);
            if (!hasVocals)
            {
                _vocalDraggable.PositionChanged -= OnVocalDraggablePositionChanged;
                Destroy(_vocalDraggable);
                _vocalDraggable = null;
            }
        }

        private void OnVocalDraggablePositionChanged(Vector2 position)
        {
            // The vocal track's on-screen rect is baked into its projection matrix
            _highwayCameraRendering.UpdateCameraProjectionMatrices();
        }

        public void CreateVocalTrackView(int highwayIndex)
        {
            _vocalImage.gameObject.SetActive(true);
            GameManager.VocalTrack.InitializeCamera(_vocalImage);
            _highwayCameraRendering.AddVocalTrack(GameManager.VocalTrack, highwayIndex);
        }

        public VocalsPlayerHUD CreateVocalsPlayerHUD()
        {
            var go = Instantiate(_vocalHudPrefab, _vocalHudParent);
            return go.GetComponent<VocalsPlayerHUD>();
        }

        public void AddTrackPlayer(TrackPlayer trackPlayer)
        {
            _highwayCameraRendering.AddTrackPlayer(trackPlayer);
        }

        protected override void GameplayDestroy()
        {
            if (_vocalDraggable != null)
            {
                _vocalDraggable.PositionChanged -= OnVocalDraggablePositionChanged;
            }
        }
    }
}
