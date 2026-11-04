import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'library' },
  {
    path: 'library',
    title: 'Library · Adaptive Reader',
    loadComponent: () => import('./features/library/library-page').then((m) => m.LibraryPage),
  },
  {
    path: 'read/:documentId',
    loadComponent: () => import('./features/reader/reader-page').then((m) => m.ReaderPage),
  },
  {
    path: 'read/:documentId/:sectionId',
    loadComponent: () => import('./features/reader/reader-page').then((m) => m.ReaderPage),
  },
  { path: '**', redirectTo: 'library' },
];
