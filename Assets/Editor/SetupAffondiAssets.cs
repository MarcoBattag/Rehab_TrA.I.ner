using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RehabTrainer.EditorTools
{
    /// <summary>
    /// Automatically configures Affondi45°_mixamo.fbx as Humanoid with two looping clips:
    /// - AffondiDestra (mirrored)
    /// - AffondiSinistra (original)
    /// Both use Body Orientation + Feet grounding so the 45° capture faces straight forward (+Z) with feet on the floor,
    /// and wires them into New Animator Controller.controller (ExerciseIndex 6 = Destra, 7 = Sinistra).
    /// Idempotent: only reimports or saves when changes are actually needed.
    /// </summary>
    [InitializeOnLoad]
    public static class SetupAffondiAssets
    {
        private const string SourceFbxPath = "Assets/Animation/Affondi45°_mixamo.fbx";
        private const string ControllerPath = "Assets/Animation/New Animator Controller.controller";

        private const string DestraClipName = "AffondiDestra";
        private const string SinistraClipName = "AffondiSinistra";
        private const int DestraExerciseIndex = 6;
        private const int SinistraExerciseIndex = 7;

        static SetupAffondiAssets()
        {
            EditorApplication.delayCall += () => RunSetup(verbose: false);
        }

        [MenuItem("Rehab TrA.I.ner/Setup Affondi Animations")]
        public static void RunSetupMenu()
        {
            RunSetup(verbose: true);
        }

        private static void RunSetup(bool verbose)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            bool changedFbx = ConfigureFbxImporter(SourceFbxPath);
            bool changedController = WireAnimatorController();

            if (changedFbx || changedController)
            {
                AssetDatabase.SaveAssets();
                Debug.Log("[SetupAffondiAssets] Affondi45°_mixamo.fbx configurato (Humanoid + Body Orientation + Feet + Destra/Sinistra) e collegato a New Animator Controller.");
            }
            else if (verbose)
            {
                Debug.Log("[SetupAffondiAssets] Tutto è già configurato correttamente.");
            }
        }

        private static bool ConfigureFbxImporter(string fbxPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
                return false;

            bool dirty = false;

            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                dirty = true;
            }

            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }

            ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
            if (defaults == null || defaults.Length == 0)
            {
                if (dirty)
                    importer.SaveAndReimport();
                return dirty;
            }

            ModelImporterClipAnimation baseClip = defaults[0];
            ModelImporterClipAnimation[] existing = importer.clipAnimations;

            bool needsClipRebuild = existing == null
                || existing.Length != 2
                || existing[0].name != DestraClipName
                || existing[1].name != SinistraClipName
                || !existing[0].mirror
                || existing[1].mirror
                || !existing[0].loopTime
                || !existing[1].loopTime
                || existing[0].keepOriginalOrientation
                || existing[1].keepOriginalOrientation
                || !existing[0].heightFromFeet
                || !existing[1].heightFromFeet;

            if (needsClipRebuild)
            {
                ModelImporterClipAnimation destra = CreateLungeClip(baseClip, DestraClipName, mirror: true);
                ModelImporterClipAnimation sinistra = CreateLungeClip(baseClip, SinistraClipName, mirror: false);
                importer.clipAnimations = new[] { destra, sinistra };
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }

            return dirty;
        }

        private static ModelImporterClipAnimation CreateLungeClip(ModelImporterClipAnimation template, string clipName, bool mirror)
        {
            return new ModelImporterClipAnimation
            {
                name = clipName,
                takeName = template.takeName,
                firstFrame = template.firstFrame,
                lastFrame = template.lastFrame,
                loopTime = true,
                loopPose = true,
                mirror = mirror,
                lockRootRotation = true,
                keepOriginalOrientation = false, // Based Upon: Body Orientation (auto-straightens 45° capture to face +Z)
                rotationOffset = 0f,
                lockRootHeightY = true,
                keepOriginalPositionY = false,
                heightFromFeet = true, // Based Upon: Feet
                lockRootPositionXZ = true,
                keepOriginalPositionXZ = true
            };
        }

        private static bool WireAnimatorController()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null || controller.layers == null || controller.layers.Length == 0)
                return false;

            AnimationClip destraClip = LoadClipByName(SourceFbxPath, DestraClipName);
            AnimationClip sinistraClip = LoadClipByName(SourceFbxPath, SinistraClipName);
            if (destraClip == null || sinistraClip == null)
                return false;

            bool dirty = false;

            AnimatorControllerParameter[] parameters = controller.parameters;
            bool hasParam = false;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].name == "ExerciseIndex" && parameters[i].type == AnimatorControllerParameterType.Int)
                {
                    hasParam = true;
                    if (parameters[i].defaultInt == DestraExerciseIndex)
                    {
                        parameters[i].defaultInt = 0;
                        controller.parameters = parameters;
                        dirty = true;
                    }
                    break;
                }
            }

            if (!hasParam)
            {
                controller.AddParameter("ExerciseIndex", AnimatorControllerParameterType.Int);
                dirty = true;
            }

            AnimatorStateMachine sm = controller.layers[0].stateMachine;

            dirty |= EnsureStateAndTransition(sm, DestraClipName, destraClip, DestraExerciseIndex, new Vector3(250f, 330f, 0f));
            dirty |= EnsureStateAndTransition(sm, SinistraClipName, sinistraClip, SinistraExerciseIndex, new Vector3(250f, 390f, 0f));

            if (dirty)
            {
                EditorUtility.SetDirty(controller);
            }

            return dirty;
        }

        private static bool EnsureStateAndTransition(
            AnimatorStateMachine sm,
            string stateName,
            AnimationClip clip,
            int exerciseIndexValue,
            Vector3 position)
        {
            bool dirty = false;

            AnimatorState targetState = sm.states
                .Select(cs => cs.state)
                .FirstOrDefault(s => s != null && s.name == stateName);

            if (targetState == null)
            {
                targetState = sm.AddState(stateName, position);
                dirty = true;
            }

            if (targetState.motion != clip)
            {
                targetState.motion = clip;
                dirty = true;
            }

            AnimatorStateTransition existing = sm.anyStateTransitions.FirstOrDefault(t =>
                t != null &&
                t.destinationState == targetState &&
                t.conditions != null &&
                t.conditions.Any(c =>
                    c.parameter == "ExerciseIndex" &&
                    c.mode == AnimatorConditionMode.Equals &&
                    Mathf.Approximately(c.threshold, exerciseIndexValue)));

            if (existing == null)
            {
                AnimatorStateTransition transition = sm.AddAnyStateTransition(targetState);
                transition.hasExitTime = false;
                transition.duration = 0f;
                transition.offset = 0f;
                transition.canTransitionToSelf = false;
                transition.AddCondition(AnimatorConditionMode.Equals, exerciseIndexValue, "ExerciseIndex");
                dirty = true;
            }

            return dirty;
        }

        private static AnimationClip LoadClipByName(string fbxPath, string clipName)
        {
            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            if (subAssets == null)
                return null;

            for (int i = 0; i < subAssets.Length; i++)
            {
                if (subAssets[i] is AnimationClip clip &&
                    !clip.name.StartsWith("__preview__") &&
                    clip.name == clipName)
                {
                    return clip;
                }
            }

            return null;
        }
    }
}
