using System;
using RehabTrainer.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.Video;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Modal overlay (Pokémon GO style) displaying step-by-step instructions,
    /// an optional demonstration VideoClip, and scrollable/paginated tabs
    /// for the currently active rehabilitation exercise.
    /// </summary>
    public class ExerciseGuideModal : MonoBehaviour
    {
        [Serializable]
        public struct ExerciseVideoEntry
        {
            public ExerciseType exercise;
            public VideoClip clip;
        }

        private struct GuideTabData
        {
            public string tabTitle;
            public string bodyText;
        }

        [Header("Modal Root & Header")]
        [SerializeField] private GameObject modalRoot;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button closeButton;

        [Header("Video Preview")]
        [SerializeField] private RawImage videoDisplay;
        [SerializeField] private VideoPlayer videoPlayer;
        [SerializeField] private GameObject videoPlaceholder;
        [SerializeField] private TMP_Text videoPlaceholderText;

        [Header("Exercise Videos (Optional - Assign in Inspector)")]
        [SerializeField] private ExerciseVideoEntry[] exerciseVideos;

        [Header("Live 3D Ghost Preview (used when no VideoClip is assigned)")]
        [SerializeField] private GhostController ghostController;
        [SerializeField] private float previewCameraDistance = 2.6f;
        [SerializeField] private float previewCameraHeight = 1.15f;
        [SerializeField] private float previewLookAtHeight = 0.95f;
        [SerializeField] private float orbitSensitivity = 0.35f;
        [SerializeField] private Color previewBackgroundColor = new Color(0.08f, 0.14f, 0.19f, 1f);

        [Header("Tabs & Scrollable Content")]
        [SerializeField] private Button[] tabButtons;
        [SerializeField] private TMP_Text[] tabButtonLabels;
        [SerializeField] private Image[] tabButtonBackgrounds;
        [SerializeField] private ScrollRect contentScrollRect;
        [SerializeField] private TMP_Text contentBodyText;
        [SerializeField] private Button prevTabButton;
        [SerializeField] private Button nextTabButton;
        [SerializeField] private Image[] pageDots;

        [Header("Tab Visual Colors")]
        [SerializeField] private Color activeTabColor = new Color(0.14f, 0.48f, 0.85f, 1f);
        [SerializeField] private Color inactiveTabColor = new Color(0.86f, 0.90f, 0.94f, 1f);
        [SerializeField] private Color activeTabTextColor = Color.white;
        [SerializeField] private Color inactiveTabTextColor = new Color(0.20f, 0.27f, 0.36f, 1f);
        [SerializeField] private Color activeDotColor = new Color(0.14f, 0.48f, 0.85f, 1f);
        [SerializeField] private Color inactiveDotColor = new Color(0.75f, 0.80f, 0.86f, 1f);

        /// <summary>Raised when the modal is closed by the user.</summary>
        public event Action OnClosed;

        public bool IsOpen => modalRoot != null && modalRoot.activeSelf;

        private GuideTabData[] _currentTabs;
        private int _activeTabIndex;
        private RenderTexture _videoRenderTexture;
        private Camera _livePreviewCamera;
        private bool _usingLivePreview;
        private bool _ghostWasPlayingBeforeGuide;
        private float _previewYawOffset;
        private float _previewPitchOffset = 6f;
        private PreviewOrbitSurface _orbitSurface;

        private void Awake()
        {
            // Enforce high-contrast dark slate background for the 3D Ghost preview even on older serialized scenes
            if (previewBackgroundColor.grayscale > 0.45f)
            {
                previewBackgroundColor = new Color(0.08f, 0.14f, 0.19f, 1f);
            }
            BindControls();
        }

        private void LateUpdate()
        {
            if (_usingLivePreview && _livePreviewCamera != null && ghostController != null)
            {
                UpdateLivePreviewCameraPose();
            }
        }

        private void OnDestroy()
        {
            UnbindControls();
            StopLivePreview();
            if (_livePreviewCamera != null)
            {
                Destroy(_livePreviewCamera.gameObject);
                _livePreviewCamera = null;
            }
            ReleaseRenderTexture();
        }

        private void BindControls()
        {
            if (closeButton != null)
                closeButton.onClick.AddListener(Close);

            if (prevTabButton != null)
                prevTabButton.onClick.AddListener(PreviousTab);

            if (nextTabButton != null)
                nextTabButton.onClick.AddListener(NextTab);

            if (tabButtons != null)
            {
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    int tabIndex = i;
                    if (tabButtons[i] != null)
                        tabButtons[i].onClick.AddListener(() => SelectTab(tabIndex));
                }
            }
        }

        private void UnbindControls()
        {
            if (closeButton != null)
                closeButton.onClick.RemoveListener(Close);

            if (prevTabButton != null)
                prevTabButton.onClick.RemoveListener(PreviousTab);

            if (nextTabButton != null)
                nextTabButton.onClick.RemoveListener(NextTab);

            if (tabButtons != null)
            {
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    if (tabButtons[i] != null)
                        tabButtons[i].onClick.RemoveAllListeners();
                }
            }
        }

        /// <summary>
        /// Opens the help modal populated with instructions and video for the given exercise.
        /// </summary>
        public void Open(ExerciseType exercise)
        {
            if (modalRoot != null)
                modalRoot.SetActive(true);

            if (titleText != null)
                titleText.text = $"Guida: {WorkoutUIManager.GetExerciseDisplayName(exercise)}";

            _currentTabs = GetGuideTabs(exercise);
            SetupTabLabels();
            SelectTab(0);
            SetupVideo(exercise);
        }

        /// <summary>
        /// Closes the help modal and stops any playing demonstration video.
        /// </summary>
        public void Close()
        {
            if (videoPlayer != null && videoPlayer.isPlaying)
                videoPlayer.Stop();

            StopLivePreview();

            if (modalRoot != null)
                modalRoot.SetActive(false);

            OnClosed?.Invoke();
        }

        public void SelectTab(int index)
        {
            if (_currentTabs == null || _currentTabs.Length == 0)
                return;

            _activeTabIndex = Mathf.Clamp(index, 0, _currentTabs.Length - 1);

            if (contentBodyText != null)
                contentBodyText.text = _currentTabs[_activeTabIndex].bodyText;

            if (contentScrollRect != null)
                contentScrollRect.verticalNormalizedPosition = 1f;

            RefreshTabVisuals();
        }

        public void PreviousTab()
        {
            if (_currentTabs == null || _currentTabs.Length == 0)
                return;

            int prev = (_activeTabIndex - 1 + _currentTabs.Length) % _currentTabs.Length;
            SelectTab(prev);
        }

        public void NextTab()
        {
            if (_currentTabs == null || _currentTabs.Length == 0)
                return;

            int next = (_activeTabIndex + 1) % _currentTabs.Length;
            SelectTab(next);
        }

        private void SetupTabLabels()
        {
            if (tabButtonLabels == null || _currentTabs == null)
                return;

            for (int i = 0; i < tabButtonLabels.Length; i++)
            {
                if (tabButtonLabels[i] != null && i < _currentTabs.Length)
                    tabButtonLabels[i].text = _currentTabs[i].tabTitle;
            }
        }

        private void RefreshTabVisuals()
        {
            if (tabButtonBackgrounds != null)
            {
                for (int i = 0; i < tabButtonBackgrounds.Length; i++)
                {
                    if (tabButtonBackgrounds[i] != null)
                        tabButtonBackgrounds[i].color = i == _activeTabIndex ? activeTabColor : inactiveTabColor;
                }
            }

            if (tabButtonLabels != null)
            {
                for (int i = 0; i < tabButtonLabels.Length; i++)
                {
                    if (tabButtonLabels[i] != null)
                        tabButtonLabels[i].color = i == _activeTabIndex ? activeTabTextColor : inactiveTabTextColor;
                }
            }

            if (pageDots != null)
            {
                for (int i = 0; i < pageDots.Length; i++)
                {
                    if (pageDots[i] != null)
                        pageDots[i].color = i == _activeTabIndex ? activeDotColor : inactiveDotColor;
                }
            }
        }

        private void SetupVideo(ExerciseType exercise)
        {
            StopLivePreview();
            VideoClip clip = FindClipForExercise(exercise);

            if (clip != null && videoPlayer != null && videoDisplay != null)
            {
                EnsureRenderTexture();
                videoDisplay.texture = _videoRenderTexture;
                videoDisplay.gameObject.SetActive(true);

                if (videoPlaceholder != null)
                    videoPlaceholder.SetActive(false);

                videoPlayer.source = VideoSource.VideoClip;
                videoPlayer.clip = clip;
                videoPlayer.isLooping = true;
                videoPlayer.renderMode = VideoRenderMode.RenderTexture;
                videoPlayer.targetTexture = _videoRenderTexture;
                videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
                videoPlayer.Play();
                return;
            }

            if (videoPlayer != null && videoPlayer.isPlaying)
                videoPlayer.Stop();

            // Fallback: Live 3D Ghost Avatar animation preview inside the modal
            if (ghostController == null)
                ghostController = FindFirstObjectByType<GhostController>();

            if (ghostController != null && videoDisplay != null)
            {
                StartLivePreview(exercise);
                return;
            }

            if (videoDisplay != null)
                videoDisplay.gameObject.SetActive(false);

            if (videoPlaceholder != null)
                videoPlaceholder.SetActive(true);

            if (videoPlaceholderText != null)
                videoPlaceholderText.text = $"Video dimostrativo: {WorkoutUIManager.GetExerciseDisplayName(exercise)}\n<size=24>(Assegna un VideoClip o un GhostController in scena)</size>";
        }

        private void StartLivePreview(ExerciseType exercise)
        {
            EnsureRenderTexture();
            EnsureLivePreviewCamera();

            _ghostWasPlayingBeforeGuide = ghostController.IsPlaying;
            int previewSide = ghostController.CurrentSideIndex;
            ghostController.ClearErrorHighlight(immediate: true);
            ghostController.SetGuidePreviewActive(true);
            ghostController.SetExerciseSide(exercise, previewSide);
            ghostController.ResumeAnimation();

            _previewYawOffset = 0f;
            _previewPitchOffset = 6f;

            _livePreviewCamera.targetTexture = _videoRenderTexture;
            _livePreviewCamera.backgroundColor = previewBackgroundColor;
            UpdateLivePreviewCameraPose();
            _livePreviewCamera.gameObject.SetActive(true);

            videoDisplay.texture = _videoRenderTexture;
            videoDisplay.raycastTarget = true;
            videoDisplay.gameObject.SetActive(true);

            EnsureOrbitSurface();

            if (videoPlaceholder != null)
                videoPlaceholder.SetActive(false);

            _usingLivePreview = true;
        }

        private void EnsureOrbitSurface()
        {
            if (videoDisplay == null)
                return;

            if (_orbitSurface == null)
            {
                _orbitSurface = videoDisplay.GetComponent<PreviewOrbitSurface>();
                if (_orbitSurface == null)
                    _orbitSurface = videoDisplay.gameObject.AddComponent<PreviewOrbitSurface>();

                _orbitSurface.OnDragged += HandlePreviewDragged;
            }
        }

        private void HandlePreviewDragged(Vector2 delta)
        {
            if (!_usingLivePreview)
                return;

            _previewYawOffset += delta.x * orbitSensitivity;
            _previewPitchOffset = Mathf.Clamp(_previewPitchOffset - delta.y * (orbitSensitivity * 0.5f), -12f, 35f);
        }

        private void StopLivePreview()
        {
            if (!_usingLivePreview)
                return;

            _usingLivePreview = false;

            if (_livePreviewCamera != null)
                _livePreviewCamera.gameObject.SetActive(false);

            if (ghostController != null)
            {
                if (!_ghostWasPlayingBeforeGuide)
                    ghostController.PauseAnimation();

                ghostController.SetGuidePreviewActive(false);
            }
        }

        private void EnsureLivePreviewCamera()
        {
            if (_livePreviewCamera != null)
                return;

            GameObject camGo = new GameObject("GhostGuidePreviewCamera");
            camGo.hideFlags = HideFlags.HideAndDontSave;
            _livePreviewCamera = camGo.AddComponent<Camera>();
            _livePreviewCamera.clearFlags = CameraClearFlags.SolidColor;
            if (previewBackgroundColor.grayscale > 0.45f)
            {
                previewBackgroundColor = new Color(0.08f, 0.14f, 0.19f, 1f);
            }
            _livePreviewCamera.backgroundColor = previewBackgroundColor;
            _livePreviewCamera.fieldOfView = 42f;
            _livePreviewCamera.nearClipPlane = 0.1f;
            _livePreviewCamera.farClipPlane = 6f;
            _livePreviewCamera.depth = -10f;

            UniversalAdditionalCameraData urpData = camGo.GetComponent<UniversalAdditionalCameraData>();
            if (urpData == null)
                urpData = camGo.AddComponent<UniversalAdditionalCameraData>();
            urpData.renderPostProcessing = false;
            urpData.renderShadows = false;
        }

        private void UpdateLivePreviewCameraPose()
        {
            Transform ghostTr = ghostController.transform;
            Vector3 lookTarget = ghostTr.position + Vector3.up * previewLookAtHeight;

            // Orbit 360° around the Ghost Avatar based on user touch/mouse drag
            Quaternion orbitRot = Quaternion.AngleAxis(_previewYawOffset, Vector3.up)
                                * Quaternion.AngleAxis(_previewPitchOffset, ghostTr.right);

            Vector3 baseOffset = ghostTr.forward * previewCameraDistance
                               + Vector3.up * (previewCameraHeight - previewLookAtHeight);
            Vector3 rotatedOffset = orbitRot * baseOffset;

            _livePreviewCamera.transform.position = lookTarget + rotatedOffset;
            _livePreviewCamera.transform.LookAt(lookTarget, Vector3.up);
        }

        private VideoClip FindClipForExercise(ExerciseType exercise)
        {
            if (exerciseVideos == null)
                return null;

            for (int i = 0; i < exerciseVideos.Length; i++)
            {
                if (exerciseVideos[i].exercise == exercise)
                    return exerciseVideos[i].clip;
            }
            return null;
        }

        private void EnsureRenderTexture()
        {
            if (_videoRenderTexture == null)
            {
                RenderTextureFormat fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32)
                    ? RenderTextureFormat.ARGB32
                    : RenderTextureFormat.Default;
                _videoRenderTexture = new RenderTexture(640, 360, 16, fmt);
                _videoRenderTexture.Create();
            }
        }

        private void ReleaseRenderTexture()
        {
            if (_videoRenderTexture != null)
            {
                _videoRenderTexture.Release();
                Destroy(_videoRenderTexture);
                _videoRenderTexture = null;
            }
        }

        private static GuideTabData[] GetGuideTabs(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Posiziona i piedi alla larghezza delle spalle con le punte leggermente rivolte verso l'esterno.\n\n" +
                                       "2. Porta indietro i fianchi e piega le ginocchia come se stessi per sederti su una sedia.\n\n" +
                                       "3. Scendi fino a portare le cosce parallele al pavimento, mantenendo il petto aperto.\n\n" +
                                       "4. Spingi sui talloni per tornare in posizione eretta."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Ginocchia che cedono verso l'interno (valgismo) o superano eccessivamente le punte.\n\n" +
                                       "• Talloni che si sollevano da terra durante la discesa.\n\n" +
                                       "• Schiena curva in avanti nella zona lombare."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Inspira durante la discesa ed espira nella risalita.\n\n" +
                                       "• Mantieni lo sguardo fisso davanti a te per aiutare l'allineamento della colonna.\n\n" +
                                       "• Inquadra l'intera figura nella fotocamera AR per un tracciamento preciso."
                        }
                    };

                case ExerciseType.PushUp:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Appoggia le mani a terra poco oltre la larghezza delle spalle, braccia tese.\n\n" +
                                       "2. Mantieni testa, tronco e gambe su una linea retta contraendo l'addome.\n\n" +
                                       "3. Piega i gomiti controllando la discesa fino a sfiorare il pavimento con il petto.\n\n" +
                                       "4. Spingi con forza per tornare alla posizione di partenza."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Bacino che cede verso il basso inarcando la schiena.\n\n" +
                                       "• Gomiti troppo aperti a 90° rispetto al busto.\n\n" +
                                       "• Movimento incompleto senza scendere abbastanza."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Tieni i gomiti inclinati a circa 45° rispetto al busto per proteggere le spalle.\n\n" +
                                       "• Se l'esercizio è troppo intenso, appoggia le ginocchia a terra mantenendo il busto allineato."
                        }
                    };

                case ExerciseType.Plank:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Appoggia gli avambracci a terra con i gomiti esattamente sotto le spalle.\n\n" +
                                       "2. Distendi le gambe indietro appoggiandoti sulle punte dei piedi.\n\n" +
                                       "3. Contrai addome e glutei formando una linea retta dalla testa ai talloni.\n\n" +
                                       "4. Mantieni la posizione respirando in modo regolare."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Bacino troppo alto (posizione a piramide) o troppo basso.\n\n" +
                                       "• Testa lasciata cadere verso il basso o collo iperesteso.\n\n" +
                                       "• Trattenere il respiro durante la tenuta."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Guarda un punto sul pavimento tra le mani per mantenere il collo neutro.\n\n" +
                                       "• Spingi leggermente gli avambracci contro il pavimento per stabilizzare le scapole."
                        }
                    };

                case ExerciseType.Situps:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Sdraiati supino con le ginocchia piegate e le piante dei piedi ben appoggiate a terra.\n\n" +
                                       "2. Incrocia le braccia sul petto o tieni le dita leggere dietro le tempie.\n\n" +
                                       "3. Contrai l'addome e solleva il busto in modo fluido verso le ginocchia.\n\n" +
                                       "4. Torna lentamente a terra controllando la discesa."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Tirare il collo con le mani creando tensione cervicale.\n\n" +
                                       "• Darsi slancio con le braccia o staccare i piedi da terra.\n\n" +
                                       "• Lasciarsi cadere bruscamente nella fase di ritorno."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Espira mentre sali e inspira mentre scendi lentamente.\n\n" +
                                       "• Concentrati sulla contrazione addominale più che sulla velocità delle ripetizioni."
                        }
                    };

                case ExerciseType.KettlebellSwing:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Piedi leggermente più larghi delle spalle, impugna il kettlebell con entrambe le mani.\n\n" +
                                       "2. Esegui un piegamento d'anca portando il peso indietro tra le gambe con schiena neutra.\n\n" +
                                       "3. Estendi energicamente anche e glutei proiettando il kettlebell all'altezza del petto.\n\n" +
                                       "4. Accompagna la discesa controllando il movimento con le anche."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Sollevare il peso usando le braccia/spalle invece della spinta delle anche.\n\n" +
                                       "• Inarcare eccessivamente la schiena nel punto più alto.\n\n" +
                                       "• Trasformare il movimento in uno squat profondo."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Le braccia funzionano come corde rilassate: tutta la potenza arriva da glutei e femorali.\n\n" +
                                       "• Mantieni le spalle basse e lontane dalle orecchie."
                        }
                    };

                case ExerciseType.Snatch:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Parti con i piedi alla larghezza delle spalle e il peso vicino al baricentro.\n\n" +
                                       "2. Estendi in modo esplosivo anche, ginocchia e caviglie guidando il peso verso l'alto.\n\n" +
                                       "3. Infila il corpo sotto il peso bloccando il braccio teso sopra la testa.\n\n" +
                                       "4. Stabilizza la posizione finale prima di riabbassare con controllo."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Allontanare troppo il peso dal corpo durante la tirata.\n\n" +
                                       "• Polso piegato indietro o spalla instabile in posizione overhead.\n\n" +
                                       "• Perdita di allineamento tra ginocchia e punte dei piedi."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Inizia con carichi leggeri o a corpo libero per perfezionare la traiettoria verticale.\n\n" +
                                       "• Mantieni il core contratto per proteggere la colonna in chiusura."
                        }
                    };

                case ExerciseType.Affondi:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Parti in piedi con il busto eretto e i piedi alla larghezza delle anche.\n\n" +
                                       "2. Fai un passo avanti e piega entrambe le ginocchia fino a circa 90°, tenendo il ginocchio anteriore allineato alla caviglia.\n\n" +
                                       "3. Spingi sul tallone del piede anteriore per tornare in posizione di partenza.\n\n" +
                                       "4. Al termine delle ripetizioni con la gamba destra, sfrutta i 5 secondi di cambio per riposizionarti e ripetere con la sinistra."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Ginocchio anteriore che cede verso l'interno o supera eccessivamente la punta del piede.\n\n" +
                                       "• Busto inclinato troppo in avanti durante la discesa.\n\n" +
                                       "• Passo troppo corto o instabilità del bacino."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Mantieni lo sguardo avanti e l'addome leggermente contratto per l'equilibrio.\n\n" +
                                       "• Scendi in modo fluido e controllato senza far sbattere il ginocchio posteriore a terra."
                        }
                    };

                case ExerciseType.ChildPose:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Mettiti in ginocchio di profilo rispetto alla fotocamera con gli alluci vicini e le ginocchia leggermente divaricate.\n\n" +
                                       "2. Porta lentamente i glutei indietro verso i talloni.\n\n" +
                                       "3. Allunga le braccia in avanti sul tappetino abbassando petto e fronte verso terra.\n\n" +
                                       "4. Mantieni la posizione respirando profondamente per tutti i secondi previsti."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Sollevare troppo il bacino lontano dai talloni.\n\n" +
                                       "• Tenere spalle e collo rigidi o contratti.\n\n" +
                                       "• Trattenere il respiro durante l'allungamento."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Usa l'orientamento Orizzontale con il corpo di profilo per un tracciamento ottimale.\n\n" +
                                       "• Rilassa la zona lombare ad ogni espirazione."
                        }
                    };

                case ExerciseType.GluteBridge:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Sdraiati supino di profilo rispetto alla fotocamera con le ginocchia piegate a circa 90° e i piedi ben appoggiati a terra.\n\n" +
                                       "2. Appoggia le braccia distese lungo i fianchi con i palmi rivolti verso il basso.\n\n" +
                                       "3. Contrai glutei e addome sollevando il bacino fino a formare una linea retta tra spalle, anche e ginocchia.\n\n" +
                                       "4. Mantieni il busto fermo e teso per i secondi indicati."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Lasciare cadere il bacino verso il basso durante la tenuta.\n\n" +
                                       "• Iperestendere eccessivamente la zona lombare invece di contrarre i glutei.\n\n" +
                                       "• Sollevare i talloni da terra o aprire le ginocchia verso l'esterno."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Spingi bene attraverso i talloni per attivare al massimo i glutei.\n\n" +
                                       "• Posiziona il telefono in Orizzontale di lato per inquadrare tutto il profilo."
                        }
                    };

                case ExerciseType.KneesToChest:
                    return new[]
                    {
                        new GuideTabData
                        {
                            tabTitle = "Esecuzione",
                            bodyText = "1. Sdraiati supino di profilo rispetto alla fotocamera con la schiena completamente rilassata a terra.\n\n" +
                                       "2. Porta entrambe le ginocchia verso il petto in modo lento e controllato.\n\n" +
                                       "3. Avvolgi le braccia intorno alle ginocchia o alle tibie esercitando una lieve trazione.\n\n" +
                                       "4. Mantieni la posizione respirando con calma per i secondi previsti."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Errori Comuni",
                            bodyText = "• Sollevare la testa e le spalle da terra creando tensione sul collo.\n\n" +
                                       "• Tirare con troppa forza causando fastidio alle ginocchia o alle anche.\n\n" +
                                       "• Non mantenere la schiena ben aderente al tappetino."
                        },
                        new GuideTabData
                        {
                            tabTitle = "Consigli",
                            bodyText = "• Mantieni testa e spalle rilassate sul tappetino per tutto il tempo.\n\n" +
                                       "• Ottimo esercizio di decompressione lombare: respira profondamente con il diaframma."
                        }
                    };

                default:
                    return new[]
                    {
                        new GuideTabData { tabTitle = "Esecuzione", bodyText = "Segui il ghost avatar 3D e mantieni il movimento fluido e controllato." },
                        new GuideTabData { tabTitle = "Errori Comuni", bodyText = "Evita compensazioni della schiena e movimenti troppo rapidi." },
                        new GuideTabData { tabTitle = "Consigli", bodyText = "Respira regolarmente e resta nell'inquadratura della fotocamera." }
                    };
            }
        }

        /// <summary>
        /// Lightweight pointer/touch drag receiver attached automatically to the Guide Modal's RawImage.
        /// </summary>
        private sealed class PreviewOrbitSurface : MonoBehaviour, IDragHandler, IPointerDownHandler
        {
            public event Action<Vector2> OnDragged;

            public void OnPointerDown(PointerEventData eventData) { }

            public void OnDrag(PointerEventData eventData)
            {
                OnDragged?.Invoke(eventData.delta);
            }
        }
    }
}
