using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_ANDROID
using Unity.Notifications.Android;
using UnityEngine.Android;
#elif UNITY_IOS
using Unity.Notifications.iOS;
#endif

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Schedules and cancels real local weekly workout reminder notifications on Android and iOS
    /// using Unity's com.unity.mobile.notifications package.
    /// </summary>
    public static class WorkoutNotificationScheduler
    {
        private const string AndroidChannelId = "rehab_trainer_reminders";
        private const string AndroidChannelName = "Promemoria Allenamento";
        private const string AndroidChannelDescription = "Notifiche settimanali per ricordare la sessione di riabilitazione AR.";

        private const string NotificationTitle = "Rehab TrA.I.ner";
        private const string NotificationBody = "È l'ora del tuo allenamento di riabilitazione! Bastano pochi minuti per mantenere la costanza.";

#if UNITY_ANDROID
        private static bool _androidChannelRegistered;
#endif

        /// <summary>
        /// Synchronizes all scheduled OS local notifications with the user's current profile
        /// (enabled flag, selected weekdays, and reminder hour/minute).
        /// </summary>
        public static void SyncSchedule(UserProfileData profile)
        {
            if (profile == null)
                return;

            CancelAll();

            if (!profile.notificationsEnabled)
                return;

            List<DayOfWeek> days = profile.GetReminderDaysOfWeek();
            if (days == null || days.Count == 0)
                return;

            int hour = Mathf.Clamp(profile.reminderHour, 0, 23);
            int minute = Mathf.Clamp(profile.reminderMinute, 0, 59);

#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureAndroidChannel();

            for (int i = 0; i < days.Count; i++)
            {
                DateTime nextFire = ComputeNextOccurrence(days[i], hour, minute);
                var notification = new AndroidNotification
                {
                    Title = NotificationTitle,
                    Text = NotificationBody,
                    FireTime = nextFire,
                    RepeatInterval = TimeSpan.FromDays(7),
                    ShouldAutoCancel = true
                };

                AndroidNotificationCenter.SendNotificationWithExplicitID(notification, AndroidChannelId, 1000 + (int)days[i]);
            }

            Debug.Log($"[WorkoutNotificationScheduler] Schedulate {days.Count} notifiche settimanali Android alle {hour:00}:{minute:00}.");
#elif UNITY_IOS && !UNITY_EDITOR
            const int weeksToPreSchedule = 4;
            int scheduledCount = 0;

            for (int i = 0; i < days.Count; i++)
            {
                DateTime firstFire = ComputeNextOccurrence(days[i], hour, minute);
                for (int week = 0; week < weeksToPreSchedule; week++)
                {
                    DateTime fireDate = firstFire.AddDays(week * 7);
                    var trigger = new iOSNotificationCalendarTrigger
                    {
                        Year = fireDate.Year,
                        Month = fireDate.Month,
                        Day = fireDate.Day,
                        Hour = fireDate.Hour,
                        Minute = fireDate.Minute,
                        Second = 0,
                        Repeats = false
                    };

                    var notification = new iOSNotification
                    {
                        Identifier = $"rehab_reminder_{(int)days[i]}_w{week}",
                        Title = NotificationTitle,
                        Body = NotificationBody,
                        ShowInForeground = true,
                        ForegroundPresentationOption = PresentationOption.Alert | PresentationOption.Sound,
                        CategoryIdentifier = "rehab_reminders",
                        ThreadIdentifier = "rehab_reminders",
                        Trigger = trigger
                    };

                    iOSNotificationCenter.ScheduleNotification(notification);
                    scheduledCount++;
                }
            }

            Debug.Log($"[WorkoutNotificationScheduler] Schedulate {scheduledCount} notifiche settimanali iOS ({days.Count} gg/sett x {weeksToPreSchedule} sett) alle {hour:00}:{minute:00}.");
#else
            Debug.Log($"[WorkoutNotificationScheduler] (Editor) Promemoria configurati: {days.Count} giorni/sett alle {hour:00}:{minute:00}.");
#endif
        }

        public static void CancelAll()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureAndroidChannel();
            AndroidNotificationCenter.CancelAllScheduledNotifications();
#elif UNITY_IOS && !UNITY_EDITOR
            iOSNotificationCenter.RemoveAllScheduledNotifications();
#endif
        }

        /// <summary>
        /// Requests native OS notification permission (Android 13+ POST_NOTIFICATIONS or iOS UserNotifications)
        /// and invokes <paramref name="onComplete"/> with true if granted.
        /// </summary>
        public static void RequestNativePermission(Action<bool> onComplete)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const string postNotifications = "android.permission.POST_NOTIFICATIONS";
            if (GetAndroidSdkInt() < 33 || Permission.HasUserAuthorizedPermission(postNotifications))
            {
                onComplete?.Invoke(true);
                return;
            }

            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => onComplete?.Invoke(true);
            callbacks.PermissionDenied += _ => onComplete?.Invoke(false);
            callbacks.PermissionDeniedAndDontAskAgain += _ => onComplete?.Invoke(false);
            Permission.RequestUserPermission(postNotifications, callbacks);
#elif UNITY_IOS && !UNITY_EDITOR
            IosPermissionRunner.Request(onComplete);
#else
            onComplete?.Invoke(true);
#endif
        }

        private static DateTime ComputeNextOccurrence(DayOfWeek targetDay, int hour, int minute)
        {
            DateTime now = DateTime.Now;
            int daysAhead = ((int)targetDay - (int)now.DayOfWeek + 7) % 7;
            DateTime candidate = new DateTime(now.Year, now.Month, now.Day, hour, minute, 0).AddDays(daysAhead);

            // If today's time already passed, schedule for next week
            if (candidate <= now.AddSeconds(15))
                candidate = candidate.AddDays(7);

            return candidate;
        }

#if UNITY_IOS && !UNITY_EDITOR
        private sealed class IosPermissionRunner : MonoBehaviour
        {
            public static void Request(Action<bool> onComplete)
            {
                GameObject runnerGo = new GameObject("RehabTrainer_IosNotificationAuth");
                DontDestroyOnLoad(runnerGo);
                IosPermissionRunner runner = runnerGo.AddComponent<IosPermissionRunner>();
                runner.StartCoroutine(runner.RequestRoutine(onComplete));
            }

            private IEnumerator RequestRoutine(Action<bool> onComplete)
            {
                var options = AuthorizationOption.Alert | AuthorizationOption.Badge | AuthorizationOption.Sound;
                bool granted = false;
                using (var req = new AuthorizationRequest(options, false))
                {
                    while (!req.IsFinished)
                    {
                        yield return null;
                    }
                    granted = req.Granted;
                }

                onComplete?.Invoke(granted);
                Destroy(gameObject);
            }
        }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private static void EnsureAndroidChannel()
        {
            if (_androidChannelRegistered)
                return;

            var channel = new AndroidNotificationChannel
            {
                Id = AndroidChannelId,
                Name = AndroidChannelName,
                Importance = Importance.High,
                Description = AndroidChannelDescription,
                EnableVibration = true,
                CanShowBadge = true
            };

            AndroidNotificationCenter.RegisterNotificationChannel(channel);
            _androidChannelRegistered = true;
        }

        private static int GetAndroidSdkInt()
        {
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    return version.GetStatic<int>("SDK_INT");
                }
            }
            catch
            {
                return 33;
            }
        }
#endif
    }
}
