using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RehabTrainer.EditorTools
{
    /// <summary>
    /// Automatically solves and generates anatomically accurate Humanoid AnimationClips (.anim)
    /// for the 3 floor isometric exercises using Y Bot's real HumanPoseHandler 3D forward kinematics
    /// and SkinnedMeshRenderer floor-contact grounding:
    /// - ChildPose.anim      (ExerciseIndex = 8)
    /// - GluteBridge.anim    (ExerciseIndex = 9)
    /// - KneesToChest.anim   (ExerciseIndex = 10)
    /// </summary>
    [InitializeOnLoad]
    public static class SetupIsometricPoseAssets
    {
        private const int CurrentGeneratorVersion = 6;
        private const string VersionPrefKey = "RehabTrainer_IsometricPoseGenVersion";

        private const string YBotPath = "Assets/Characters/Y Bot.fbx";
        private const string XBotPath = "Assets/Characters/X Bot.fbx";
        private const string ControllerPath = "Assets/Animation/New Animator Controller.controller";

        private const string ChildPosePath = "Assets/Animation/ChildPose.anim";
        private const string GluteBridgePath = "Assets/Animation/GluteBridge.anim";
        private const string KneesToChestPath = "Assets/Animation/KneesToChest.anim";

        private const int ChildPoseIndex = 8;
        private const int GluteBridgeIndex = 9;
        private const int KneesToChestIndex = 10;

        private const float ClipDuration = 4.0f;

        private struct SagittalParams
        {
            public float rootPitchDeg;
            public float spineFB;
            public float chestFB;
            public float upperChestFB;
            public float neckFB;
            public float headFB;
            public float hipFB;
            public float hipIO;
            public float hipTwist;
            public float kneeStretch;
            public float footUD;
            public float toesUD;
            public float shoulderDU;
            public float shoulderFB;
            public float armDU;
            public float armFB;
            public float armTwist;
            public float elbowStretch;
            public float forearmTwist;
            public float handDU;
        }

        private struct BoneSnapshot
        {
            public Vector3 head;
            public Vector3 headForward;
            public Vector3 headUp;
            public Vector3 neck;
            public Vector3 chest;
            public Vector3 chestForward;
            public Vector3 spine;
            public Vector3 hips;
            public Vector3 shoulderL;
            public Vector3 elbowL;
            public Vector3 handL;
            public Vector3 hipL;
            public Vector3 kneeL;
            public Vector3 ankleL;
            public Vector3 toesL;
            public Vector3 headBackSkin;
            public Vector3 chestBackSkin;
            public Vector3 spineBackSkin;
            public Vector3 hipsBackSkin;
        }

        private sealed class RigEvalContext : IDisposable
        {
            public readonly GameObject instance;
            public readonly Animator animator;
            public readonly HumanPoseHandler poseHandler;
            public readonly SkinnedMeshRenderer[] renderers;
            public readonly Dictionary<string, int> muscleIndex;
            private readonly Vector3 _headLocalFacing;
            private readonly Vector3 _chestLocalFacing;
            private readonly Vector3 _headLocalBackSkin;
            private readonly Vector3 _chestLocalBackSkin;
            private readonly Vector3 _spineLocalBackSkin;
            private readonly Vector3 _hipsLocalBackSkin;
            public HumanPose bindTPose;
            public HumanPose workPose;

            public RigEvalContext(GameObject prefab)
            {
                instance = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                instance.name = "__TempIsometricPoseSolver__";
                instance.hideFlags = HideFlags.HideAndDontSave;

                animator = instance.GetComponent<Animator>();
                renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);

                Transform tHeadBind = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform tChestBind = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform tSpineBind = animator.GetBoneTransform(HumanBodyBones.Spine) ?? animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform tHipsBind = animator.GetBoneTransform(HumanBodyBones.Hips);
                _headLocalFacing = tHeadBind != null ? tHeadBind.InverseTransformDirection(Vector3.forward) : Vector3.forward;
                _chestLocalFacing = tChestBind != null ? tChestBind.InverseTransformDirection(Vector3.forward) : Vector3.forward;

                // Measure true posterior skin surface points on the mesh in bind T-pose (back faces -Z)
                _headLocalBackSkin = CaptureLocalPosteriorSkinPoint(tHeadBind, -0.10f);
                _chestLocalBackSkin = CaptureLocalPosteriorSkinPoint(tChestBind, -0.12f);
                _spineLocalBackSkin = CaptureLocalPosteriorSkinPoint(tSpineBind, -0.11f);
                _hipsLocalBackSkin = CaptureLocalPosteriorSkinPoint(tHipsBind, -0.12f);

                poseHandler = new HumanPoseHandler(animator.avatar, instance.transform);

                bindTPose = new HumanPose();
                poseHandler.GetHumanPose(ref bindTPose);

                workPose = new HumanPose
                {
                    bodyPosition = bindTPose.bodyPosition,
                    bodyRotation = Quaternion.identity,
                    muscles = (float[])bindTPose.muscles.Clone()
                };

                muscleIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                string[] names = HumanTrait.MuscleName;
                for (int i = 0; i < names.Length; i++)
                {
                    muscleIndex[names[i]] = i;
                }
            }

            public void ApplyParams(in SagittalParams p)
            {
                Array.Copy(bindTPose.muscles, workPose.muscles, bindTPose.muscles.Length);
                workPose.bodyPosition = new Vector3(0f, 1.0f, 0f);
                workPose.bodyRotation = Quaternion.Euler(p.rootPitchDeg, 0f, 0f);

                SetM("Spine Front-Back", p.spineFB);
                SetM("Chest Front-Back", p.chestFB);
                SetM("UpperChest Front-Back", p.upperChestFB);
                SetM("Neck Nod Down-Up", p.neckFB);
                SetM("Head Nod Down-Up", p.headFB);

                SetSym("Upper Leg Front-Back", p.hipFB);
                SetSym("Upper Leg In-Out", p.hipIO);
                SetSym("Upper Leg Twist In-Out", p.hipTwist);
                SetSym("Lower Leg Stretch", p.kneeStretch);
                SetSym("Foot Up-Down", p.footUD);
                SetSym("Toes Up-Down", p.toesUD);

                SetSym("Shoulder Down-Up", p.shoulderDU);
                SetSym("Shoulder Front-Back", p.shoulderFB);
                SetSym("Arm Down-Up", p.armDU);
                SetSym("Arm Front-Back", p.armFB);
                SetSym("Arm Twist In-Out", p.armTwist);
                SetSym("Forearm Stretch", p.elbowStretch);
                SetSym("Forearm Twist In-Out", p.forearmTwist);
                SetSym("Hand Down-Up", p.handDU);

                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                poseHandler.SetHumanPose(ref workPose);
            }

            private void SetSym(string suffix, float val)
            {
                SetM("Left " + suffix, val);
                SetM("Right " + suffix, val);
            }

            private void SetM(string name, float val)
            {
                if (muscleIndex.TryGetValue(name, out int idx))
                    workPose.muscles[idx] = Mathf.Clamp(val, -1f, 1f);
            }

            public BoneSnapshot ReadBones()
            {
                Transform tHead = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform tNeck = animator.GetBoneTransform(HumanBodyBones.Neck);
                Transform tChest = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform tSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform tHips = animator.GetBoneTransform(HumanBodyBones.Hips);

                Transform tShoulderL = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform tElbowL = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform tHandL = animator.GetBoneTransform(HumanBodyBones.LeftHand);

                Transform tHipL = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform tKneeL = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform tAnkleL = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform tToesL = animator.GetBoneTransform(HumanBodyBones.LeftToes);

                return new BoneSnapshot
                {
                    head = tHead != null ? tHead.position : Vector3.zero,
                    headForward = tHead != null ? tHead.TransformDirection(_headLocalFacing) : Vector3.forward,
                    headUp = tHead != null ? tHead.up : Vector3.up,
                    neck = tNeck != null ? tNeck.position : (tHead != null ? tHead.position : Vector3.zero),
                    chest = tChest != null ? tChest.position : tSpine.position,
                    chestForward = tChest != null ? tChest.TransformDirection(_chestLocalFacing) : Vector3.forward,
                    spine = tSpine != null ? tSpine.position : tHips.position,
                    hips = tHips != null ? tHips.position : Vector3.zero,
                    shoulderL = tShoulderL != null ? tShoulderL.position : Vector3.zero,
                    elbowL = tElbowL != null ? tElbowL.position : Vector3.zero,
                    handL = tHandL != null ? tHandL.position : Vector3.zero,
                    hipL = tHipL != null ? tHipL.position : Vector3.zero,
                    kneeL = tKneeL != null ? tKneeL.position : Vector3.zero,
                    ankleL = tAnkleL != null ? tAnkleL.position : Vector3.zero,
                    toesL = tToesL != null ? tToesL.position : (tAnkleL != null ? tAnkleL.position : Vector3.zero),
                    headBackSkin = tHead != null ? tHead.TransformPoint(_headLocalBackSkin) : Vector3.zero,
                    chestBackSkin = tChest != null ? tChest.TransformPoint(_chestLocalBackSkin) : Vector3.zero,
                    spineBackSkin = tSpine != null ? tSpine.TransformPoint(_spineLocalBackSkin) : Vector3.zero,
                    hipsBackSkin = tHips != null ? tHips.TransformPoint(_hipsLocalBackSkin) : Vector3.zero
                };
            }

            private Vector3 CaptureLocalPosteriorSkinPoint(Transform bone, float fallbackBackZOffset)
            {
                if (bone == null)
                    return Vector3.zero;

                float targetY = bone.position.y;
                float minZ = float.PositiveInfinity;
                Mesh baked = new Mesh();
                try
                {
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        SkinnedMeshRenderer smr = renderers[r];
                        if (smr == null || smr.sharedMesh == null)
                            continue;

                        baked.Clear();
                        smr.BakeMesh(baked, true);
                        Vector3[] verts = baked.vertices;
                        Transform tr = smr.transform;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            Vector3 wp = tr.position + tr.rotation * verts[i];
                            if (Mathf.Abs(wp.x) <= 0.14f && Mathf.Abs(wp.y - targetY) <= 0.06f)
                            {
                                if (wp.z < minZ)
                                    minZ = wp.z;
                            }
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }

                float skinZ = float.IsInfinity(minZ) ? (bone.position.z + fallbackBackZOffset) : minZ;
                return bone.InverseTransformPoint(new Vector3(0f, targetY, skinZ));
            }

            public float ComputeMinMeshWorldY()
            {
                float minY = float.PositiveInfinity;
                Mesh baked = new Mesh();
                try
                {
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        SkinnedMeshRenderer smr = renderers[r];
                        if (smr == null || smr.sharedMesh == null)
                            continue;

                        baked.Clear();
                        smr.BakeMesh(baked, true);
                        Vector3[] verts = baked.vertices;
                        Transform tr = smr.transform;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            // BakeMesh(true) already applies scale; apply rotation + position only
                            Vector3 wp = tr.position + tr.rotation * verts[i];
                            if (wp.y < minY)
                                minY = wp.y;
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }

                return float.IsInfinity(minY) ? 0f : minY;
            }

            public void Dispose()
            {
                poseHandler?.Dispose();
                if (instance != null)
                    UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static SetupIsometricPoseAssets()
        {
            EditorApplication.delayCall += () =>
            {
                bool needsVersionUpgrade = EditorPrefs.GetInt(VersionPrefKey, 0) < CurrentGeneratorVersion;
                RunSetup(forceRegenerate: needsVersionUpgrade, verbose: needsVersionUpgrade);
            };
        }

        [MenuItem("Rehab TrA.I.ner/Generate Isometric Pose Animations")]
        public static void GenerateMenu()
        {
            RunSetup(forceRegenerate: true, verbose: true);
        }

        private static void RunSetup(bool forceRegenerate, bool verbose)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            GameObject rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(YBotPath);
            if (rigPrefab == null)
                rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(XBotPath);

            if (rigPrefab == null)
                return;

            Animator prefabAnim = rigPrefab.GetComponent<Animator>();
            if (prefabAnim == null || prefabAnim.avatar == null || !prefabAnim.avatar.isHuman)
                return;

            bool needClips = forceRegenerate
                || AssetDatabase.LoadAssetAtPath<AnimationClip>(ChildPosePath) == null
                || AssetDatabase.LoadAssetAtPath<AnimationClip>(GluteBridgePath) == null
                || AssetDatabase.LoadAssetAtPath<AnimationClip>(KneesToChestPath) == null;

            bool changedClips = false;
            if (needClips)
            {
                using (RigEvalContext ctx = new RigEvalContext(rigPrefab))
                {
                    changedClips |= SolveAndSaveClip(ctx, ChildPosePath, "ChildPose", SolveChildPose, forceRegenerate, verbose);
                    changedClips |= SolveAndSaveClip(ctx, GluteBridgePath, "GluteBridge", SolveGluteBridge, forceRegenerate, verbose);
                    changedClips |= SolveAndSaveClip(ctx, KneesToChestPath, "KneesToChest", SolveKneesToChest, forceRegenerate, verbose);
                }

                EditorPrefs.SetInt(VersionPrefKey, CurrentGeneratorVersion);
            }

            bool changedController = WireAnimatorController();

            if (changedClips || changedController)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[SetupIsometricPoseAssets] Pose isometriche 3D risolte su Y Bot e salvate (ChildPose=8, GluteBridge=9, KneesToChest=10).");
            }
            else if (verbose)
            {
                Debug.Log("[SetupIsometricPoseAssets] Tutte le animazioni isometriche sono già aggiornate.");
            }
        }

        private static bool SolveAndSaveClip(
            RigEvalContext ctx,
            string assetPath,
            string clipName,
            Func<RigEvalContext, SagittalParams> solver,
            bool forceRegenerate,
            bool verbose)
        {
            AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
            if (existing != null && !forceRegenerate)
                return false;

            SagittalParams solved = solver(ctx);
            ctx.ApplyParams(in solved);

            // Ground the character via true SkinnedMeshRenderer vertex minimum so lowest point touches Y = 0
            float minY = ctx.ComputeMinMeshWorldY();
            float humanScale = Mathf.Max(0.2f, ctx.animator.humanScale);
            float solvedRootY = ctx.workPose.bodyPosition.y - (minY / humanScale);

            // Refine grounding in HumanPose space once more for sub-millimeter floor alignment
            ctx.workPose.bodyPosition = new Vector3(0f, solvedRootY, 0f);
            ctx.instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            ctx.poseHandler.SetHumanPose(ref ctx.workPose);
            float residualMinY = ctx.ComputeMinMeshWorldY();
            solvedRootY -= (residualMinY / humanScale);
            ctx.workPose.bodyPosition = new Vector3(0f, solvedRootY, 0f);
            ctx.poseHandler.SetHumanPose(ref ctx.workPose);

            AnimationClip targetClip = existing != null ? existing : new AnimationClip();
            targetClip.name = clipName;
            targetClip.frameRate = 30f;

            WriteHumanPoseToClip(targetClip, ctx.workPose);

            if (existing == null)
            {
                AssetDatabase.CreateAsset(targetClip, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(targetClip);
            }

            // Final verification pass using clip.SampleAnimation on the actual AnimationClip
            ctx.instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            targetClip.SampleAnimation(ctx.instance, 0f);
            float sampledMinY = ctx.ComputeMinMeshWorldY();
            if (Mathf.Abs(sampledMinY) > 0.004f)
            {
                solvedRootY -= (sampledMinY / humanScale);
                ctx.workPose.bodyPosition = new Vector3(0f, solvedRootY, 0f);
                WriteRootCurvesOnly(targetClip, ctx.workPose.bodyPosition, ctx.workPose.bodyRotation);
                EditorUtility.SetDirty(targetClip);
            }

            if (verbose)
            {
                ctx.instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                targetClip.SampleAnimation(ctx.instance, 0f);
                BoneSnapshot b = ctx.ReadBones();
                float finalMinY = ctx.ComputeMinMeshWorldY();
                float hipAngle = Vector3.Angle(b.shoulderL - b.hipL, b.kneeL - b.hipL);
                float kneeAngle = Vector3.Angle(b.hipL - b.kneeL, b.ankleL - b.kneeL);
                Debug.Log($"[SetupIsometricPoseAssets] {clipName}: minMeshY={finalMinY:F3}m | Angolo Anca={hipAngle:F1}° | Angolo Ginocchio={kneeAngle:F1}° | HeadY={b.head.y:F2} HipY={b.hipL.y:F2} KneeY={b.kneeL.y:F2} AnkleY={b.ankleL.y:F2} HandY={b.handL.y:F2}");
            }

            return true;
        }

        #region 3D Forward-Kinematics Pose Solvers

        private static SagittalParams SolveChildPose(RigEvalContext ctx)
        {
            // Extended Child's Pose (Balasana):
            // Shins & tops of feet flat on mat, glutes resting back on heels, chest folded over thighs,
            // forehead resting near mat, arms stretched straight forward on the floor.
            float[] pitchSeeds = { 95f, 112f, 128f, 82f };
            SagittalParams best = default;
            float bestCost = float.PositiveInfinity;

            for (int s = 0; s < pitchSeeds.Length; s++)
            {
                SagittalParams seed = new SagittalParams
                {
                    rootPitchDeg = pitchSeeds[s],
                    spineFB = -0.6f,
                    chestFB = -0.5f,
                    upperChestFB = -0.4f,
                    neckFB = 0.1f,
                    headFB = 0.1f,
                    hipFB = -0.95f,
                    hipIO = 0.16f,
                    hipTwist = 0f,
                    kneeStretch = -0.95f,
                    footUD = -0.85f,
                    toesUD = -0.4f,
                    shoulderDU = 0.65f,
                    shoulderFB = 0.35f,
                    armDU = 0.88f,
                    armFB = 0.35f,
                    armTwist = 0f,
                    elbowStretch = 0.88f,
                    forearmTwist = 0f,
                    handDU = 0.15f
                };

                SagittalParams candidate = OptimizeSagittal(ctx, seed, ChildPoseCost);
                float c = EvaluateOnce(ctx, candidate, ChildPoseCost);
                if (c < bestCost)
                {
                    bestCost = c;
                    best = candidate;
                }
            }

            return best;
        }

        private static float ChildPoseCost(in BoneSnapshot b, in SagittalParams p)
        {
            // Reference floor plane yFloor estimated from knee bone center (~5.5cm above kneeling skin)
            float yFloor = b.kneeL.y - 0.055f;
            float side = b.hipL.x <= 0f ? -1f : 1f;
            float cost = 0f;

            // 1. Shins & tops of feet flat on the mat along -Z, knees comfortably apart, feet aligned behind
            cost += 55f * Sqr((b.ankleL.y - yFloor) - 0.058f);
            cost += 45f * Sqr((b.toesL.y - yFloor) - 0.025f);
            cost += 35f * PenaltyBelow(b.kneeL.z - b.ankleL.z, 0.34f);
            cost += 25f * PenaltyBelow(b.ankleL.z - b.toesL.z, 0.10f);
            cost += 35f * Sqr(b.kneeL.x - side * 0.15f);
            cost += 35f * Sqr(b.ankleL.x - side * 0.11f);
            cost += 30f * Sqr(b.toesL.x - side * 0.09f);

            // 2. Glutes / Hips sitting right back over heels (deep knee & hip fold)
            cost += 40f * Sqr((b.hipL.z - b.ankleL.z) - 0.06f);
            cost += 40f * Sqr((b.hipL.y - yFloor) - 0.19f);

            // 3. Chest folded low over thighs/knees, advancing in +Z, facing down toward mat
            cost += 30f * PenaltyBelow(b.shoulderL.z - b.hipL.z, 0.33f);
            cost += 35f * Sqr((b.shoulderL.y - yFloor) - 0.19f);
            cost += 25f * PenaltyBelow(-b.chestForward.y, 0.65f);

            // 4. Forehead resting on mat in front of knees, face pointing straight down (-Y)
            cost += 35f * PenaltyBelow(b.head.z - b.shoulderL.z, 0.10f);
            cost += 55f * Sqr((b.head.y - yFloor) - 0.105f);
            cost += 25f * Sqr(b.headForward.y + 0.94f);

            // 5. Arms stretched straight forward on the mat in front of head (shoulder-width parallel)
            cost += 35f * PenaltyBelow(b.elbowL.z - b.head.z, 0.04f);
            cost += 40f * PenaltyBelow(b.handL.z - b.elbowL.z, 0.19f);
            cost += 55f * Sqr((b.elbowL.y - yFloor) - 0.045f);
            cost += 65f * Sqr((b.handL.y - yFloor) - 0.025f);
            cost += 30f * Sqr(b.handL.x - side * 0.16f);
            cost += 25f * Sqr(b.elbowL.x - side * 0.17f);

            cost += 0.25f * (Sqr(p.armTwist) + Sqr(p.forearmTwist));
            return cost;
        }

        private static SagittalParams SolveGluteBridge(RigEvalContext ctx)
        {
            // Supine Glute Bridge:
            // Head, shoulders, arms & feet flat on the floor (yFloor); hips lifted high so
            // Shoulder -> Hip -> Knee forms a taut 180° straight line; shins vertical (~85-90° knee bend).
            float[] pitchSeeds = { -114f, -106f, -122f };
            SagittalParams best = default;
            float bestCost = float.PositiveInfinity;

            for (int s = 0; s < pitchSeeds.Length; s++)
            {
                SagittalParams seed = new SagittalParams
                {
                    rootPitchDeg = pitchSeeds[s],
                    spineFB = 0.05f,
                    chestFB = 0.05f,
                    upperChestFB = 0.0f,
                    neckFB = -0.35f,
                    headFB = -0.25f,
                    hipFB = 0.65f,
                    hipIO = 0.04f,
                    hipTwist = 0f,
                    kneeStretch = -0.45f,
                    footUD = 0.15f,
                    toesUD = 0.0f,
                    shoulderFB = -0.15f,
                    armDU = -0.82f,
                    armFB = -0.42f,
                    armTwist = 0f,
                    elbowStretch = 0.90f,
                    forearmTwist = 0f,
                    handDU = 0.05f
                };

                SagittalParams candidate = OptimizeSagittal(ctx, seed, GluteBridgeCost);
                float c = EvaluateOnce(ctx, candidate, GluteBridgeCost);
                if (c < bestCost)
                {
                    bestCost = c;
                    best = candidate;
                }
            }

            return best;
        }

        private static float GluteBridgeCost(in BoneSnapshot b, in SagittalParams p)
        {
            // Floor plane defined by the flat sole under ankle/toes
            float yFloor = b.ankleL.y - 0.08f;
            float side = b.hipL.x <= 0f ? -1f : 1f;
            float targetLegTrackX = side * 0.145f; // Hip-to-shoulder width (~29cm between knee/ankle centers, zero valgus!)
            float cost = 0f;

            // 1. Supine ordering along Z (Head -> Shoulder -> Hip -> Knee) & chest facing upward
            cost += 30f * PenaltyBelow(b.shoulderL.z - b.head.z, 0.14f);
            cost += 30f * PenaltyBelow(b.hipL.z - b.shoulderL.z, 0.35f);
            cost += 30f * PenaltyBelow(b.kneeL.z - b.hipL.z, 0.28f);
            cost += 25f * PenaltyBelow(b.chestForward.y, 0.70f);

            // 2. Head & Shoulders resting flat on the floor plane yFloor, while Foot sole is flat on yFloor
            cost += 55f * Sqr((b.shoulderL.y - yFloor) - 0.11f);
            cost += 55f * Sqr((b.head.y - yFloor) - 0.09f);
            cost += 35f * Sqr(b.headForward.y - 0.92f); // Looking straight up at ceiling (neutral neck on mat)
            cost += 50f * Sqr((b.toesL.y - yFloor) - 0.025f);
            cost += 25f * PenaltyBelow(b.toesL.z - b.ankleL.z, 0.11f);

            // 3. TAUT STRAIGHT LINE from Shoulder -> Hip -> Knee (180° bridge, NO sagging hips!)
            // Evaluate sagittal-plane bridge alignment so widening knees to hip-width stays 180° taut from profile
            Vector2 torsoSag = new Vector2(b.hipL.z - b.shoulderL.z, b.hipL.y - b.shoulderL.y);
            Vector2 thighSag = new Vector2(b.kneeL.z - b.hipL.z, b.kneeL.y - b.hipL.y);
            float bridgeDeviationRad = Vector2.Angle(torsoSag, thighSag) * Mathf.Deg2Rad;
            cost += 95f * Sqr(bridgeDeviationRad);

            // Keep spine straight (prevent lumbar over-arching while bridging)
            Vector3 midTorsoTarget = Vector3.Lerp(b.shoulderL, b.hipL, 0.55f);
            cost += 30f * Sqr(b.spine.y - midTorsoTarget.y);

            // Ensure hips are genuinely elevated in a bridge
            cost += 40f * PenaltyBelow(b.hipL.y - b.shoulderL.y, 0.20f);
            cost += 40f * PenaltyBelow(b.kneeL.y - b.hipL.y, 0.14f);

            // 4. Shins vertical in BOTH profile (Z) AND front view (X): knees, ankles, and toes strictly parallel at hip-width!
            cost += 45f * Sqr((b.ankleL.z - b.kneeL.z) - 0.04f);
            cost += 95f * Sqr(b.kneeL.x - targetLegTrackX);
            cost += 95f * Sqr(b.ankleL.x - targetLegTrackX);
            cost += 80f * Sqr(b.toesL.x - (side * 0.150f));

            // 5. Arms straight and resting FLAT on the floor beside the body (clear of the hips/legs)
            cost += 30f * PenaltyBelow(b.elbowL.z - b.shoulderL.z, 0.20f);
            cost += 30f * PenaltyBelow(b.handL.z - b.elbowL.z, 0.20f);
            cost += 55f * Sqr((b.elbowL.y - yFloor) - 0.055f);
            cost += 60f * Sqr((b.handL.y - yFloor) - 0.035f);
            cost += 30f * Sqr(b.elbowL.x - (side * 0.24f));
            cost += 30f * Sqr(b.handL.x - (side * 0.25f));

            cost += 0.4f * (Sqr(p.spineFB) + Sqr(p.chestFB) + Sqr(p.upperChestFB));
            return cost;
        }

        private static SagittalParams SolveKneesToChest(RigEvalContext ctx)
        {
            // Supine Double Knee-to-Chest (Apanasana):
            // Sacrum, lumbar spine, dorsal/thoracic back, and back of head ALL resting flush on the floor;
            // thighs folded tightly onto chest/abdomen, knees deeply bent, hands holding knees/upper shins.
            float[] pitchSeeds = { -94f, -90f, -98f, -86f };
            SagittalParams best = default;
            float bestCost = float.PositiveInfinity;

            for (int s = 0; s < pitchSeeds.Length; s++)
            {
                SagittalParams seed = new SagittalParams
                {
                    rootPitchDeg = pitchSeeds[s],
                    spineFB = -0.32f,
                    chestFB = -0.22f,
                    upperChestFB = -0.12f,
                    neckFB = -0.10f,
                    headFB = -0.05f,
                    hipFB = -1.0f,
                    hipIO = 0.05f,
                    hipTwist = 0f,
                    kneeStretch = -0.92f,
                    footUD = -0.25f,
                    toesUD = 0f,
                    shoulderDU = -0.15f,
                    shoulderFB = 0.35f,
                    armDU = -0.10f,
                    armFB = 0.68f,
                    armTwist = -0.15f,
                    elbowStretch = -0.20f,
                    forearmTwist = 0f,
                    handDU = -0.15f
                };

                SagittalParams candidate = OptimizeSagittal(ctx, seed, KneesToChestCost);
                float c = EvaluateOnce(ctx, candidate, KneesToChestCost);
                if (c < bestCost)
                {
                    bestCost = c;
                    best = candidate;
                }
            }

            return best;
        }

        private static float KneesToChestCost(in BoneSnapshot b, in SagittalParams p)
        {
            // Reference floor plane from actual dorsal/thoracic back skin!
            float yMat = b.chestBackSkin.y;
            float cost = 0f;

            // 1. TRUE BACK-SKIN FLATNESS: dorsal/thoracic, lumbar, sacrum/glutes, and back of head ALL flush on yMat!
            cost += 140f * Sqr(b.spineBackSkin.y - yMat);
            cost += 120f * Sqr(b.hipsBackSkin.y - yMat);
            cost += 120f * Sqr(b.headBackSkin.y - yMat);

            // Prevent lumbar hyperextension (keep spine gently flattened into the mat, never arched)
            cost += 40f * PenaltyBelow(-p.spineFB, 0.12f);
            cost += 30f * PenaltyBelow(-p.chestFB, 0.05f);

            // Supine ordering & face/chest pointing straight UP (+Y)
            cost += 30f * PenaltyBelow(b.hips.z - b.shoulderL.z, 0.35f);
            cost += 30f * PenaltyBelow(b.shoulderL.z - b.head.z, 0.14f);
            cost += 30f * Sqr(b.headForward.y - 0.95f);
            cost += 25f * PenaltyBelow(b.chestForward.y, 0.82f);

            // 2. Knees pulled tightly BACK toward chest/shoulders (-Z) and snugly down toward the ribcage (parallel hip-width)
            float side = b.hipL.x <= 0f ? -1f : 1f;
            cost += 65f * Sqr((b.kneeL.z - b.hipL.z) - (-0.27f));
            cost += 55f * Sqr((b.kneeL.y - yMat) - 0.32f);
            cost += 55f * Sqr(b.kneeL.x - (side * 0.13f));

            // 3. Shins deeply folded toward +Z and suspended cleanly above the pelvis/floor (parallel to knees)
            cost += 45f * PenaltyBelow(b.ankleL.z - b.kneeL.z, 0.34f);
            cost += 45f * Sqr((b.ankleL.y - yMat) - 0.25f);
            cost += 40f * PenaltyBelow(b.toesL.y - yMat, 0.16f);
            cost += 55f * Sqr(b.ankleL.x - (side * 0.12f));
            cost += 40f * Sqr(b.toesL.x - (side * 0.12f));

            // 4. Hands holding right below the knees on the upper shins without lifting the dorsal back off the mat
            Vector3 shinGripTarget = Vector3.Lerp(b.kneeL, b.ankleL, 0.18f) + new Vector3(0f, 0.035f, 0f);
            cost += 75f * (b.handL - shinGripTarget).sqrMagnitude;

            // Keep shoulders relaxed toward the mat (don't shrug/lift upper back) & elbows above floor
            cost += 35f * PenaltyBelow(b.elbowL.y - (yMat + 0.03f), 0f);
            cost += 20f * Sqr(b.elbowL.x - (side * 0.24f));

            return cost;
        }

        private delegate float PoseCostFn(in BoneSnapshot bones, in SagittalParams p);

        private static float EvaluateOnce(RigEvalContext ctx, in SagittalParams p, PoseCostFn costFn)
        {
            ctx.ApplyParams(in p);
            BoneSnapshot bones = ctx.ReadBones();
            return costFn(in bones, in p);
        }

        private static SagittalParams OptimizeSagittal(RigEvalContext ctx, SagittalParams current, PoseCostFn costFn)
        {
            float bestCost = EvaluateOnce(ctx, in current, costFn);
            float[] muscleSteps = { 0.35f, 0.18f, 0.09f, 0.045f, 0.02f, 0.008f };
            float[] pitchSteps = { 12f, 6f, 3f, 1.5f, 0.7f, 0.3f };

            const int paramCount = 20;

            for (int stage = 0; stage < muscleSteps.Length; stage++)
            {
                float mStep = muscleSteps[stage];
                float pStep = pitchSteps[stage];

                for (int sweep = 0; sweep < 2; sweep++)
                {
                    for (int idx = 0; idx < paramCount; idx++)
                    {
                        float delta = (idx == 0) ? pStep : mStep;

                        SagittalParams plus = AdjustParam(current, idx, +delta);
                        float cPlus = EvaluateOnce(ctx, in plus, costFn);
                        if (cPlus < bestCost)
                        {
                            bestCost = cPlus;
                            current = plus;
                            continue;
                        }

                        SagittalParams minus = AdjustParam(current, idx, -delta);
                        float cMinus = EvaluateOnce(ctx, in minus, costFn);
                        if (cMinus < bestCost)
                        {
                            bestCost = cMinus;
                            current = minus;
                        }
                    }
                }
            }

            return current;
        }

        private static SagittalParams AdjustParam(SagittalParams p, int index, float delta)
        {
            switch (index)
            {
                case 0:  p.rootPitchDeg = Mathf.Clamp(p.rootPitchDeg + delta, -175f, 175f); break;
                case 1:  p.spineFB      = Mathf.Clamp(p.spineFB + delta, -1f, 1f); break;
                case 2:  p.chestFB      = Mathf.Clamp(p.chestFB + delta, -1f, 1f); break;
                case 3:  p.upperChestFB = Mathf.Clamp(p.upperChestFB + delta, -1f, 1f); break;
                case 4:  p.neckFB       = Mathf.Clamp(p.neckFB + delta, -1f, 1f); break;
                case 5:  p.headFB       = Mathf.Clamp(p.headFB + delta, -1f, 1f); break;
                case 6:  p.hipFB        = Mathf.Clamp(p.hipFB + delta, -1f, 1f); break;
                case 7:  p.hipIO        = Mathf.Clamp(p.hipIO + delta, -1f, 1f); break;
                case 8:  p.hipTwist     = Mathf.Clamp(p.hipTwist + delta, -1f, 1f); break;
                case 9:  p.kneeStretch  = Mathf.Clamp(p.kneeStretch + delta, -1f, 1f); break;
                case 10: p.footUD       = Mathf.Clamp(p.footUD + delta, -1f, 1f); break;
                case 11: p.toesUD       = Mathf.Clamp(p.toesUD + delta, -1f, 1f); break;
                case 12: p.shoulderDU   = Mathf.Clamp(p.shoulderDU + delta, -1f, 1f); break;
                case 13: p.shoulderFB   = Mathf.Clamp(p.shoulderFB + delta, -1f, 1f); break;
                case 14: p.armDU        = Mathf.Clamp(p.armDU + delta, -1f, 1f); break;
                case 15: p.armFB        = Mathf.Clamp(p.armFB + delta, -1f, 1f); break;
                case 16: p.armTwist     = Mathf.Clamp(p.armTwist + delta, -1f, 1f); break;
                case 17: p.elbowStretch = Mathf.Clamp(p.elbowStretch + delta, -1f, 1f); break;
                case 18: p.forearmTwist = Mathf.Clamp(p.forearmTwist + delta, -1f, 1f); break;
                case 19: p.handDU       = Mathf.Clamp(p.handDU + delta, -1f, 1f); break;
            }
            return p;
        }

        private static float Sqr(float x) => x * x;

        private static float PenaltyBelow(float value, float minAllowed)
        {
            return value < minAllowed ? Sqr(minAllowed - value) : 0f;
        }

        #endregion

        #region Serialization to Humanoid AnimationClip

        private static void WriteHumanPoseToClip(AnimationClip clip, in HumanPose pose)
        {
            clip.ClearCurves();

            WriteRootCurvesOnly(clip, pose.bodyPosition, pose.bodyRotation);

            string[] muscleNames = HumanTrait.MuscleName;
            int bodyMuscleCount = Mathf.Min(55, muscleNames.Length); // Exclude fingers (55..94) to keep hands naturally relaxed
            for (int i = 0; i < bodyMuscleCount; i++)
            {
                string mName = muscleNames[i];
                float val = Mathf.Clamp(pose.muscles[i], -1f, 1f);

                if (mName == "Chest Front-Back")
                {
                    SetBreathingEditorCurve(clip, mName, val, 0.03f);
                }
                else
                {
                    SetConstantEditorCurve(clip, mName, val);
                }
            }

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.loopBlend = true;
            settings.loopBlendOrientation = true;
            settings.loopBlendPositionY = true;
            settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.heightFromFeet = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
        }

        private static void WriteRootCurvesOnly(AnimationClip clip, Vector3 bodyPos, Quaternion bodyRot)
        {
            SetConstantEditorCurve(clip, "RootT.x", bodyPos.x);
            SetConstantEditorCurve(clip, "RootT.y", bodyPos.y);
            SetConstantEditorCurve(clip, "RootT.z", bodyPos.z);

            SetConstantEditorCurve(clip, "RootQ.x", bodyRot.x);
            SetConstantEditorCurve(clip, "RootQ.y", bodyRot.y);
            SetConstantEditorCurve(clip, "RootQ.z", bodyRot.z);
            SetConstantEditorCurve(clip, "RootQ.w", bodyRot.w);
        }

        private static void SetConstantEditorCurve(AnimationClip clip, string propertyName, float value)
        {
            AnimationCurve curve = new AnimationCurve(
                new Keyframe(0f, value, 0f, 0f),
                new Keyframe(ClipDuration, value, 0f, 0f));
            EditorCurveBinding binding = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), propertyName);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        private static void SetBreathingEditorCurve(AnimationClip clip, string propertyName, float baseValue, float amplitude)
        {
            float v0 = Mathf.Clamp(baseValue, -1f, 1f);
            float vPeak = Mathf.Clamp(baseValue + amplitude, -1f, 1f);
            AnimationCurve curve = new AnimationCurve(
                new Keyframe(0f, v0, 0f, 0f),
                new Keyframe(ClipDuration * 0.5f, vPeak, 0f, 0f),
                new Keyframe(ClipDuration, v0, 0f, 0f));
            EditorCurveBinding binding = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), propertyName);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        #endregion

        #region Animator Controller Wiring

        private static bool WireAnimatorController()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null || controller.layers == null || controller.layers.Length == 0)
                return false;

            AnimationClip childPoseClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ChildPosePath);
            AnimationClip gluteBridgeClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(GluteBridgePath);
            AnimationClip kneesToChestClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(KneesToChestPath);

            if (childPoseClip == null || gluteBridgeClip == null || kneesToChestClip == null)
                return false;

            bool dirty = false;

            if (!controller.parameters.Any(p => p.name == "ExerciseIndex" && p.type == AnimatorControllerParameterType.Int))
            {
                controller.AddParameter("ExerciseIndex", AnimatorControllerParameterType.Int);
                dirty = true;
            }

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            dirty |= EnsureStateAndTransition(sm, "ChildPose", childPoseClip, ChildPoseIndex, new Vector3(250f, 450f, 0f));
            dirty |= EnsureStateAndTransition(sm, "GluteBridge", gluteBridgeClip, GluteBridgeIndex, new Vector3(250f, 510f, 0f));
            dirty |= EnsureStateAndTransition(sm, "KneesToChest", kneesToChestClip, KneesToChestIndex, new Vector3(250f, 570f, 0f));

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

        #endregion
    }
}
