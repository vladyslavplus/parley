"use client";

import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useLocale } from "next-intl";

import { LIMITS } from "@/constants/limits";
import { queryKeys } from "@/constants/query-keys";
import type {
  NotificationPage,
  NotificationPreferences,
  NotificationPreferencesUpdate,
  UnreadCount,
} from "@/features/notifications/types";
import { BACKEND_PATHS } from "@/constants/routes";
import { backendJson } from "@/lib/api/bff-client";

export interface NotificationPaging {
  after: string | null;
  limit: number;
}

// The unread count behind the bell. It polls only while the tab is visible
// (`refetchIntervalInBackground` stays off) and refetches on window focus.
export function useUnreadCount() {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.notificationsUnreadCount(),
    queryFn: () =>
      backendJson<UnreadCount>(BACKEND_PATHS.notificationsUnreadCount, {
        locale,
      }),
    refetchInterval: LIMITS.notificationsPollIntervalMs,
    refetchIntervalInBackground: false,
  });
}

// One keyset page of the viewer's notifications, newest first. The previous
// page stays on screen while the next one loads.
export function useNotificationList(
  filters: { unreadOnly: boolean },
  paging: NotificationPaging,
) {
  const locale = useLocale();
  const query = {
    unreadOnly: filters.unreadOnly ? "true" : undefined,
    after: paging.after ?? undefined,
    limit: paging.limit,
  };
  return useQuery({
    queryKey: queryKeys.notificationsList(query),
    queryFn: () =>
      backendJson<NotificationPage>(BACKEND_PATHS.notifications, {
        locale,
        query,
      }),
    placeholderData: keepPreviousData,
  });
}

export function useNotificationPreferences() {
  const locale = useLocale();
  return useQuery({
    queryKey: queryKeys.notificationsPreferences(),
    queryFn: () =>
      backendJson<NotificationPreferences>(
        BACKEND_PATHS.notificationsPreferences,
        {
          locale,
        },
      ),
  });
}

// Every notification query is refreshed after a change, so the bell, the list
// and the count agree.
function useInvalidateNotifications() {
  const queryClient = useQueryClient();
  return () =>
    queryClient.invalidateQueries({
      queryKey: [...queryKeys.all, "notifications"],
    });
}

export function useMarkNotificationRead() {
  const locale = useLocale();
  const invalidate = useInvalidateNotifications();
  return useMutation({
    mutationFn: (id: string) =>
      backendJson<unknown>(
        BACKEND_PATHS.notificationRead,
        {
          method: "POST",
          locale,
        },
        { id },
      ),
    onSettled: () => invalidate(),
  });
}

export function useMarkAllNotificationsRead() {
  const locale = useLocale();
  const invalidate = useInvalidateNotifications();
  return useMutation({
    mutationFn: () =>
      backendJson<unknown>(BACKEND_PATHS.notificationsReadAll, {
        method: "POST",
        locale,
      }),
    onSettled: () => invalidate(),
  });
}

// Saves the switches with the version the viewer read. A 409 is resolved by the
// caller; a successful save replaces the cached settings.
export function useSaveNotificationPreferences() {
  const locale = useLocale();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: NotificationPreferencesUpdate) =>
      backendJson<NotificationPreferences>(
        BACKEND_PATHS.notificationsPreferences,
        {
          method: "PUT",
          body: input,
          locale,
        },
      ),
    onSuccess: (saved) => {
      queryClient.setQueryData(queryKeys.notificationsPreferences(), saved);
    },
  });
}
