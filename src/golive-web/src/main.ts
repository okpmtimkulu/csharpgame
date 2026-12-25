// The JIT compiler comes along on purpose: it compiles the Angular components that the player writes.
import '@angular/compiler';
import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';

bootstrapApplication(App, appConfig).catch(error => console.error(error));
