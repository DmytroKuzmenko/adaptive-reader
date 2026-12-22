import { CanDeactivateFn } from '@angular/router';
import { ImportPage } from './import-page';

export const LEAVE_UNSAVED_IMPORT_MESSAGE = 'Leave without importing? The text you pasted or the file you chose will be lost.';

/** Asks before leaving the import page with text or a file that was not imported (Slice 12). */
export const unsavedImportGuard: CanDeactivateFn<ImportPage> = (page) =>
  !page.hasUnsavedInput() || window.confirm(LEAVE_UNSAVED_IMPORT_MESSAGE);
