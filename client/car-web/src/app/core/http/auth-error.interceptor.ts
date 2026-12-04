import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';

/** 401 → sign-in page; 403 auth.no-role → unauthorized page. Other errors go to the caller. */
export const authErrorInterceptor: HttpInterceptorFn = (req, next) => {
  const router = inject(Router);
  const auth = inject(AuthService);
  return next(req).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && !req.url.startsWith('/auth/')) {
        if (error.status === 401) {
          auth.clear();
          void router.navigate(['/login'], { queryParams: { returnUrl: router.url } });
        } else if (error.status === 403 && error.error?.code === 'auth.no-role') {
          void router.navigate(['/unauthorized']);
        }
      }
      return throwError(() => error);
    }),
  );
};
