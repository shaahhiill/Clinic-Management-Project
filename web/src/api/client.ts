import createClient from 'openapi-fetch';
import type { components, paths } from './schema';
import { markActive, leave } from '../app/activity';

export type Schemas = components['schemas'];

export const api = createClient<paths>({ headers: { 'X-Clinic-Request': '1' } });

api.use({
  onResponse({ request, response, schemaPath }) {
    if (response.status === 401 && schemaPath !== '/api/auth/sign-in') leave('ended');
    else if (response.ok && schemaPath !== '/api/auth/sign-out' && !request.headers.has('X-Clinic-Background')) markActive();
  },
});

/** A failure in words the user can read. `fields` matches form fields by their API name. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly fields: Record<string, string> = {},
    /** The server wants a code from the authenticator app first. */
    readonly needsCode = false,
  ) {
    super(message);
  }
}

/** Returns the data, or throws an ApiError. */
export async function call<T>(request: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  let result;
  try {
    result = await request;
  } catch {
    throw new ApiError(0, 'The server could not be reached. Check your connection and try again.');
  }
  const { data, error, response } = result;
  if (response.ok) return data as T;
  if (response.status === 429) throw new ApiError(429, 'Too many attempts. Wait a minute and try again.');

  const problem = (error ?? {}) as { title?: string; detail?: string; errors?: Record<string, string[]>; needsCode?: boolean };
  const fields = Object.fromEntries(Object.entries(problem.errors ?? {}).map(([k, v]) => [k, v.join(' ')]));
  const message = problem.errors
    ? 'Check the highlighted fields.'
    : (problem.detail ??
      (response.status === 400
        ? 'Something is missing. Complete the form and try again.'
        : 'Something went wrong on the server. Nothing was changed.'));
  throw new ApiError(response.status, message, fields, problem.needsCode);
}
