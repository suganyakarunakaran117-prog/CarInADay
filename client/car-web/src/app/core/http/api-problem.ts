import { HttpErrorResponse } from '@angular/common/http';

/** RFC 9457 problem returned by the API, with the catalogue error code. */
export interface ApiProblem {
  status: number;
  code: string;
  title: string;
  errors: Record<string, string[]>;
  traceId?: string;
}

export function toProblem(error: unknown): ApiProblem {
  if (error instanceof HttpErrorResponse) {
    const body = (error.error ?? {}) as Partial<ApiProblem> & { title?: string };
    const fallback: Record<number, string> = {
      0: 'The server could not be reached. Check that the API is running.',
      401: 'Please sign in.',
      403: 'You are not allowed to do this.',
      404: 'Not found.',
      409: 'This CAR was changed by someone else. Reload it and try again.',
      413: 'The file is too large (maximum 25 MB).',
      415: 'This file type is not allowed.',
      422: 'This action is not possible in the current state.',
      500: 'Something went wrong on the server. Try again later.',
    };
    return {
      status: error.status,
      code: body.code ?? `http.${error.status}`,
      title: body.title ?? fallback[error.status] ?? 'Request failed.',
      errors: body.errors ?? {},
      traceId: body.traceId,
    };
  }
  return { status: 0, code: 'client.error', title: 'Unexpected error.', errors: {} };
}
