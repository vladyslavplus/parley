"use client";

import { API_ROUTES } from "@/constants/routes";
import { HEADERS, MEDIA_TYPES } from "@/constants/session";
import {
  apiErrorFromResponse,
  networkError,
  type ApiError,
} from "@/lib/errors";

import type { paths } from "./schema";

type Method = "GET" | "POST" | "PUT" | "DELETE";

export interface BffRequest {
  method?: Method;
  body?: unknown;
  query?: Record<string, string | number | null | undefined>;
  headers?: Record<string, string>;
  locale: string;
  signal?: AbortSignal;
}

type BackendPath = keyof paths;

// Values for the {name} placeholders of a backend path template.
export type BackendPathParams = Record<string, string | number>;

// Fills the {name} placeholders of an OpenAPI path template with encoded values.
export function concreteBackendPath(
  template: BackendPath,
  params: BackendPathParams = {},
): string {
  return template.replace(/\{(\w+)\}/g, (_, name: string) => {
    const value = params[name];
    if (value === undefined) {
      throw new Error(`Missing value for backend path parameter "${name}"`);
    }
    return encodeURIComponent(String(value));
  });
}

function withQuery(url: string, query: BffRequest["query"]): string {
  if (!query) return url;
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== null && value !== undefined) params.set(key, String(value));
  }
  const text = params.toString();
  return text ? `${url}?${text}` : url;
}

export async function bffFetch(
  url: string,
  {
    method = "GET",
    body,
    query,
    headers: extraHeaders,
    locale,
    signal,
  }: BffRequest,
): Promise<Response> {
  const headers: Record<string, string> = {
    [HEADERS.accept]: MEDIA_TYPES.json,
    [HEADERS.acceptLanguage]: locale,
    ...extraHeaders,
  };
  if (body !== undefined) headers[HEADERS.contentType] = MEDIA_TYPES.json;
  let response: Response;
  try {
    response = await fetch(withQuery(url, query), {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: "same-origin",
      signal,
    });
  } catch (err) {
    if (err instanceof DOMException && err.name === "AbortError") {
      throw err;
    }
    throw networkError();
  }
  if (!response.ok) throw await apiErrorFromResponse(response);
  return response;
}

// Typed call to a data endpoint through the BFF proxy. `path` is checked
// against the generated OpenAPI paths; `params` fills its {name} placeholders;
// `T` is the response model.
export async function backendJson<T>(
  path: BackendPath,
  request: BffRequest,
  params?: BackendPathParams,
): Promise<T> {
  const response = await bffFetch(
    `${API_ROUTES.backend}${concreteBackendPath(path, params)}`,
    request,
  );
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

export async function backendVoid(
  path: BackendPath,
  request: BffRequest,
  params?: BackendPathParams,
): Promise<void> {
  await bffFetch(
    `${API_ROUTES.backend}${concreteBackendPath(path, params)}`,
    request,
  );
}

export type { ApiError };
