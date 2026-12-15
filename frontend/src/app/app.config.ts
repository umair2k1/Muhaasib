import { ApplicationConfig, provideBrowserGlobalErrorListeners, isDevMode, provideAppInitializer } from '@angular/core';
import { provideRouter } from '@angular/router';
import { withInterceptors } from '@angular/common/http';
import { provideServiceWorker } from '@angular/service-worker';
import { provideApiConfig } from './core/api/api-config';
import { branchContextInterceptor } from './core/interceptors/branch-context.interceptor';
import { authInterceptor } from './core/interceptors/auth.interceptor';
import { idempotencyInterceptor } from './core/interceptors/idempotency.interceptor';
import { correlationIdInterceptor } from './core/interceptors/correlation-id.interceptor';
import { deviceIdInterceptor } from './core/interceptors/device-id.interceptor';
import { silentRefreshInitializer } from './core/auth/silent-refresh';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideApiConfig(withInterceptors([branchContextInterceptor, deviceIdInterceptor, idempotencyInterceptor, authInterceptor, correlationIdInterceptor])),
    provideAppInitializer(() => silentRefreshInitializer()()),
    provideServiceWorker('ngsw-worker.js', {
      enabled: !isDevMode(),
      registrationStrategy: 'registerWhenStable:30000',
    }),
  ],
};
