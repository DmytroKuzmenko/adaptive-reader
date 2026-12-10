import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_BOTTOM_SHEET_DATA, MatBottomSheetRef } from '@angular/material/bottom-sheet';
import { MatIconModule } from '@angular/material/icon';

export interface SelectionSheetData {
  text: string;
  /** The selection equals a surface form already saved from this sentence. */
  saved: boolean;
  /** Headwords and phrases can be saved; a selection without a letter cannot (MVP_SPEC edge cases). */
  canSave: boolean;
}

export type SelectionSheetAction = 'save';

/**
 * The action sheet for a selection (MVP_SPEC S9). Explain and Listen arrive with their slices; until then the sheet
 * offers only saving.
 */
@Component({
  selector: 'app-selection-sheet',
  imports: [MatButtonModule, MatIconModule],
  template: `
    <p class="selected" lang="">{{ data.text }}</p>
    <div class="actions">
      @if (data.saved) {
        <button mat-stroked-button type="button" disabled><mat-icon>check</mat-icon>Saved</button>
      } @else {
        <button mat-flat-button type="button" [disabled]="!data.canSave" (click)="choose('save')">
          <mat-icon>bookmark_add</mat-icon>Save to Learning
        </button>
      }
      <button mat-button type="button" (click)="close()">Close</button>
    </div>
  `,
  styles: `
    .selected {
      margin: 8px 0 16px;
      font: var(--mat-sys-title-large);
      overflow-wrap: anywhere;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      padding-bottom: 8px;
    }
  `,
})
export class SelectionSheet {
  protected readonly data = inject<SelectionSheetData>(MAT_BOTTOM_SHEET_DATA);
  private readonly ref = inject<MatBottomSheetRef<SelectionSheet, SelectionSheetAction>>(MatBottomSheetRef);

  protected choose(action: SelectionSheetAction): void {
    this.ref.dismiss(action);
  }

  protected close(): void {
    this.ref.dismiss();
  }
}
