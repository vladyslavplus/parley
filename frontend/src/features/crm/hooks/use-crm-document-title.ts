"use client";

import { useEffect } from "react";

import { APP_NAME } from "@/constants/app";

export function useCrmDocumentTitle(title: string | null | undefined) {
  useEffect(() => {
    if (title) {
      document.title = `${title} · ${APP_NAME}`;
    }
  }, [title]);
}
