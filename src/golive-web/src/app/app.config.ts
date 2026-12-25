import { registerLocaleData } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import southAfrica from '@angular/common/locales/en-ZA';
import { ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { bankToken } from './core/bank';

registerLocaleData(southAfrica);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    { provide: LOCALE_ID, useValue: 'en-ZA' },
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([bankToken])),
  ],
};
