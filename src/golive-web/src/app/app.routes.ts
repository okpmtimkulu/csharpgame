import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', title: 'Board · Go Live', loadComponent: () => import('./pages/board').then(m => m.BoardPage) },
  { path: 'ticket/:id', title: 'Ticket · Go Live', loadComponent: () => import('./pages/workbench').then(m => m.WorkbenchPage) },
  { path: 'architecture/:sprint', title: 'Architecture board · Go Live', loadComponent: () => import('./pages/architecture').then(m => m.ArchitecturePage) },
  { path: 'office', pathMatch: 'full', redirectTo: 'office/crm' },
  { path: 'office/:desk', title: 'Back office · Go Live', loadComponent: () => import('./pages/office').then(m => m.OfficePage) },
  { path: 'operations', title: 'Operations · Go Live', loadComponent: () => import('./pages/operations').then(m => m.OperationsPage) },
  { path: 'console', title: 'API console · Go Live', loadComponent: () => import('./pages/console').then(m => m.ConsolePage) },
  { path: 'lab', title: 'Lab · Go Live', loadComponent: () => import('./pages/lab').then(m => m.LabPage) },
  { path: 'career', title: 'Career · Go Live', loadComponent: () => import('./pages/career').then(m => m.CareerPage) },
  { path: '**', redirectTo: '' },
];
