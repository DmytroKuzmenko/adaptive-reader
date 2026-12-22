import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { ImportPage } from './import-page';
import { LEAVE_UNSAVED_IMPORT_MESSAGE, unsavedImportGuard } from './unsaved-import-guard';

const run = (unsaved: boolean) =>
  unsavedImportGuard({ hasUnsavedInput: () => unsaved } as ImportPage, {} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, {} as RouterStateSnapshot);

describe('unsavedImportGuard', () => {
  it('leaves without asking when nothing would be lost', () => {
    const confirm = vi.spyOn(window, 'confirm');

    expect(run(false)).toBe(true);
    expect(confirm).not.toHaveBeenCalled();
  });

  it('asks before losing pasted text and follows the answer', () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);

    expect(run(true)).toBe(false);
    expect(run(true)).toBe(true);
    expect(confirm).toHaveBeenCalledWith(LEAVE_UNSAVED_IMPORT_MESSAGE);
  });
});
