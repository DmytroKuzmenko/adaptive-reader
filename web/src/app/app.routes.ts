import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'library' },
  {
    path: 'library',
    title: 'Library · Adaptive Reader',
    loadComponent: () => import('./features/library/library-page').then((m) => m.LibraryPage),
  },
  {
    path: 'library/add',
    title: 'Add text · Adaptive Reader',
    loadComponent: () => import('./features/import/import-page').then((m) => m.ImportPage),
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
