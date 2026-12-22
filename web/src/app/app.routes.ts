import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth-guard';
import { unsavedImportGuard } from './features/import/unsaved-import-guard';

export const routes: Routes = [
  {
    path: 'login',
    title: 'Sign in · Adaptive Reader',
    loadComponent: () => import('./features/login/login-page').then((m) => m.LoginPage),
  },
  {
    // Everything else needs a session (MVP_SPEC S14).
    path: '',
    canActivateChild: [authGuard],
    children: [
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
        canDeactivate: [unsavedImportGuard],
      },
      {
        path: 'read/:documentId',
        loadComponent: () => import('./features/reader/reader-page').then((m) => m.ReaderPage),
      },
      {
        path: 'read/:documentId/:sectionId',
        loadComponent: () => import('./features/reader/reader-page').then((m) => m.ReaderPage),
      },
      {
        path: 'vocabulary',
        title: 'Vocabulary · Adaptive Reader',
        loadComponent: () => import('./features/vocabulary/vocabulary-list-page').then((m) => m.VocabularyListPage),
      },
      {
        path: 'vocabulary/:id',
        title: 'Vocabulary item · Adaptive Reader',
        loadComponent: () => import('./features/vocabulary/vocabulary-item-page').then((m) => m.VocabularyItemPage),
      },
      {
        path: 'settings',
        title: 'Settings · Adaptive Reader',
        loadComponent: () => import('./features/settings/settings-page').then((m) => m.SettingsPage),
      },
      { path: '**', redirectTo: 'library' },
    ],
  },
];
