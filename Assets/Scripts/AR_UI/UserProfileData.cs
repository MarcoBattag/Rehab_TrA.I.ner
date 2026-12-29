using System;
using System.Collections.Generic;
using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AR_UI
{
    public enum AvatarGender
    {
        Male = 0,
        Female = 1
    }

    public enum BodyArea
    {
        Chest = 0,
        Back = 1,
        Arms = 2,
        Shoulders = 3,
        Abs = 4,
        Legs = 5,
        Glutes = 6,
        FullBody = 7
    }

    public enum NotificationFrequency
    {
        TwoPerWeek = 2,
        ThreePerWeek = 3,
        FourPerWeek = 4,
        Custom = 0
    }

    /// <summary>
    /// Stores the user's first-access onboarding choices (avatar gender, camera consent,
    /// workout reminder frequency, and rehabilitation focus/injury body areas).
    /// Persisted in PlayerPrefs as JSON so other modules (e.g., 3D Ghost Avatar) can read it.
    /// </summary>
    [Serializable]
    public class UserProfileData
    {
        public bool onboardingCompleted;
        public AvatarGender gender = AvatarGender.Male;
        public bool cameraPermissionGranted;
        public bool notificationsEnabled = true;
        public NotificationFrequency notificationFrequency = NotificationFrequency.ThreePerWeek;
        public int customDaysPerWeek = 3;
        public List<BodyArea> selectedBodyAreas = new List<BodyArea>();

        public int EffectiveDaysPerWeek =>
            notificationFrequency == NotificationFrequency.Custom
                ? Mathf.Clamp(customDaysPerWeek, 1, 7)
                : (int)notificationFrequency;

        public bool HasArea(BodyArea area)
        {
            return selectedBodyAreas != null && selectedBodyAreas.Contains(area);
        }

        /// <summary>
        /// Returns true if the given exercise targets one of the user's selected rehabilitation/focus areas.
        /// </summary>
        public bool IsExerciseRecommended(ExerciseType exercise)
        {
            if (selectedBodyAreas == null || selectedBodyAreas.Count == 0 || HasArea(BodyArea.FullBody))
                return false;

            switch (exercise)
            {
                case ExerciseType.AirSquat:
                    return HasArea(BodyArea.Legs) || HasArea(BodyArea.Glutes);
                case ExerciseType.PushUp:
                    return HasArea(BodyArea.Chest) || HasArea(BodyArea.Arms) || HasArea(BodyArea.Shoulders);
                case ExerciseType.Plank:
                    return HasArea(BodyArea.Abs) || HasArea(BodyArea.Back) || HasArea(BodyArea.Shoulders);
                case ExerciseType.Situps:
                    return HasArea(BodyArea.Abs);
                case ExerciseType.KettlebellSwing:
                    return HasArea(BodyArea.Back) || HasArea(BodyArea.Glutes) || HasArea(BodyArea.Legs);
                case ExerciseType.Snatch:
                    return HasArea(BodyArea.Shoulders) || HasArea(BodyArea.Back) || HasArea(BodyArea.Arms) || HasArea(BodyArea.Legs);
                case ExerciseType.Affondi:
                    return HasArea(BodyArea.Legs) || HasArea(BodyArea.Glutes);
                case ExerciseType.ChildPose:
                    return HasArea(BodyArea.Back) || HasArea(BodyArea.Shoulders);
                case ExerciseType.GluteBridge:
                    return HasArea(BodyArea.Glutes) || HasArea(BodyArea.Back) || HasArea(BodyArea.Legs);
                case ExerciseType.KneesToChest:
                    return HasArea(BodyArea.Back) || HasArea(BodyArea.Abs);
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// Static helper to load, save, and reset UserProfileData in PlayerPrefs.
    /// </summary>
    public static class UserProfileStore
    {
        private const string ProfilePrefsKey = "RehabTrainer_UserProfile_v1";

        public static UserProfileData Load()
        {
            string json = PlayerPrefs.GetString(ProfilePrefsKey, string.Empty);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    UserProfileData data = JsonUtility.FromJson<UserProfileData>(json);
                    if (data != null)
                    {
                        if (data.selectedBodyAreas == null)
                            data.selectedBodyAreas = new List<BodyArea>();
                        return data;
                    }
                }
                catch (Exception)
                {
                    // Fallback to fresh profile if corrupted
                }
            }

            return new UserProfileData();
        }

        public static void Save(UserProfileData data)
        {
            if (data == null)
                return;

            PlayerPrefs.SetString(ProfilePrefsKey, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
        }

        public static void ResetOnboarding()
        {
            UserProfileData data = Load();
            data.onboardingCompleted = false;
            Save(data);
        }

        public static string GetBodyAreaDisplayName(BodyArea area)
        {
            switch (area)
            {
                case BodyArea.Chest:     return "Petto";
                case BodyArea.Back:      return "Schiena";
                case BodyArea.Arms:      return "Braccia";
                case BodyArea.Shoulders: return "Spalle";
                case BodyArea.Abs:       return "Addominali";
                case BodyArea.Legs:      return "Gambe";
                case BodyArea.Glutes:    return "Glutei";
                case BodyArea.FullBody:  return "Tutto il corpo";
                default:                 return area.ToString();
            }
        }
    }
}
