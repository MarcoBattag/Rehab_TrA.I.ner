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

    public enum RehabLevel
    {
        Iniziale = 0,
        Intermedio = 1,
        Avanzato = 2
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
        public string userName = string.Empty;
        public RehabLevel rehabLevel = RehabLevel.Intermedio;
        public AvatarGender gender = AvatarGender.Male;
        public bool cameraPermissionGranted;
        public bool notificationsEnabled = true;
        public NotificationFrequency notificationFrequency = NotificationFrequency.ThreePerWeek;
        public int customDaysPerWeek = 3;
        /// <summary>Bitmask of selected weekdays for Custom reminders: bit 0=Mon, 1=Tue, 2=Wed, 3=Thu, 4=Fri, 5=Sat, 6=Sun.</summary>
        public int customDaysMask = 0b0010101; // Default: L, Me, V
        public int reminderHour = 18;
        public int reminderMinute = 0;
        public List<BodyArea> selectedBodyAreas = new List<BodyArea>();

        public int EffectiveDaysPerWeek
        {
            get
            {
                if (notificationFrequency == NotificationFrequency.Custom)
                {
                    int count = CountSelectedCustomDays();
                    return count > 0 ? count : Mathf.Clamp(customDaysPerWeek, 1, 7);
                }
                return (int)notificationFrequency;
            }
        }

        public bool IsCustomDaySelected(int mondayZeroIndex)
        {
            if (mondayZeroIndex < 0 || mondayZeroIndex > 6)
                return false;
            return (customDaysMask & (1 << mondayZeroIndex)) != 0;
        }

        public void SetCustomDaySelected(int mondayZeroIndex, bool selected)
        {
            if (mondayZeroIndex < 0 || mondayZeroIndex > 6)
                return;

            if (selected)
                customDaysMask |= (1 << mondayZeroIndex);
            else
                customDaysMask &= ~(1 << mondayZeroIndex);

            customDaysPerWeek = Mathf.Clamp(CountSelectedCustomDays(), 1, 7);
        }

        public int CountSelectedCustomDays()
        {
            int c = 0;
            for (int i = 0; i < 7; i++)
            {
                if ((customDaysMask & (1 << i)) != 0)
                    c++;
            }
            return c;
        }

        public List<DayOfWeek> GetReminderDaysOfWeek()
        {
            var result = new List<DayOfWeek>(7);
            switch (notificationFrequency)
            {
                case NotificationFrequency.TwoPerWeek:
                    result.Add(DayOfWeek.Tuesday);
                    result.Add(DayOfWeek.Friday);
                    break;
                case NotificationFrequency.ThreePerWeek:
                    result.Add(DayOfWeek.Monday);
                    result.Add(DayOfWeek.Wednesday);
                    result.Add(DayOfWeek.Friday);
                    break;
                case NotificationFrequency.FourPerWeek:
                    result.Add(DayOfWeek.Monday);
                    result.Add(DayOfWeek.Tuesday);
                    result.Add(DayOfWeek.Thursday);
                    result.Add(DayOfWeek.Saturday);
                    break;
                case NotificationFrequency.Custom:
                default:
                    // Map bit 0..6 (Mon..Sun) -> System.DayOfWeek
                    DayOfWeek[] map =
                    {
                        DayOfWeek.Monday,
                        DayOfWeek.Tuesday,
                        DayOfWeek.Wednesday,
                        DayOfWeek.Thursday,
                        DayOfWeek.Friday,
                        DayOfWeek.Saturday,
                        DayOfWeek.Sunday
                    };
                    for (int i = 0; i < 7; i++)
                    {
                        if (IsCustomDaySelected(i))
                            result.Add(map[i]);
                    }
                    if (result.Count == 0)
                    {
                        result.Add(DayOfWeek.Monday);
                        result.Add(DayOfWeek.Wednesday);
                        result.Add(DayOfWeek.Friday);
                    }
                    break;
            }
            return result;
        }

        public static readonly string[] WeekdayShortLabels = { "L", "Ma", "Me", "G", "V", "S", "D" };

        public int[] GetActiveWeekdays()
        {
            List<DayOfWeek> days = GetReminderDaysOfWeek();
            int[] indices = new int[days.Count];
            for (int i = 0; i < days.Count; i++)
                indices[i] = ((int)days[i] + 6) % 7; // Monday=0 .. Sunday=6
            return indices;
        }

        public string GetFormattedReminderTime()
        {
            return $"{Mathf.Clamp(reminderHour, 0, 23):00}:{Mathf.Clamp(reminderMinute, 0, 59):00}";
        }

        public string GetUserInitials()
        {
            if (string.IsNullOrWhiteSpace(userName))
                return "P";

            string[] parts = userName.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";

            return char.ToUpperInvariant(parts[0][0]).ToString();
        }

        public int GetDefaultRepsForLevel()
        {
            switch (rehabLevel)
            {
                case RehabLevel.Iniziale: return 8;
                case RehabLevel.Avanzato: return 15;
                default:                  return 10;
            }
        }

        public int GetDefaultHoldSecondsForLevel()
        {
            switch (rehabLevel)
            {
                case RehabLevel.Iniziale: return 20;
                case RehabLevel.Avanzato: return 45;
                default:                  return 30;
            }
        }

        public string GetRehabLevelDisplayName() => GetRehabLevelDisplayName(rehabLevel);

        public static string GetRehabLevelDisplayName(RehabLevel level)
        {
            switch (level)
            {
                case RehabLevel.Iniziale: return "Iniziale";
                case RehabLevel.Avanzato: return "Avanzato";
                default:                  return "Intermedio";
            }
        }

        public bool HasArea(BodyArea area)
        {
            return selectedBodyAreas != null && selectedBodyAreas.Contains(area);
        }

        /// <summary>
        /// Returns true if the given exercise targets one of the user's selected rehabilitation/focus areas.
        /// </summary>
        public bool IsExerciseRecommended(ExerciseType exercise)
        {
            if (selectedBodyAreas == null || selectedBodyAreas.Count == 0)
                return false;

            if (HasArea(BodyArea.FullBody))
            {
                return exercise == ExerciseType.AirSquat
                    || exercise == ExerciseType.PushUp
                    || exercise == ExerciseType.Plank
                    || exercise == ExerciseType.KettlebellSwing
                    || exercise == ExerciseType.Snatch
                    || exercise == ExerciseType.Affondi;
            }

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
