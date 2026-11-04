import { Component, inject } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MAX_TITLE_LENGTH, notBlank } from '../../import/validators';

@Component({
  selector: 'app-rename-dialog',
  imports: [MatButtonModule, MatDialogModule, MatFormFieldModule, MatInputModule, ReactiveFormsModule],
  template: `
    <h2 mat-dialog-title>Rename document</h2>
    <form (ngSubmit)="save()">
      <mat-dialog-content>
        <mat-form-field class="full">
          <mat-label>Title</mat-label>
          <input matInput [formControl]="title" [maxlength]="maxLength" autocomplete="off" />
          @if (title.hasError('blank')) {
            <mat-error>The title cannot be empty.</mat-error>
          }
        </mat-form-field>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancel</button>
        <button mat-flat-button type="submit" [disabled]="title.invalid">Save</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: '.full { width: 100%; }',
})
export class RenameDialog {
  private readonly ref = inject<MatDialogRef<RenameDialog, string>>(MatDialogRef);
  private readonly data = inject<{ title: string }>(MAT_DIALOG_DATA);

  protected readonly maxLength = MAX_TITLE_LENGTH;
  protected readonly title = new FormControl(this.data.title, {
    nonNullable: true,
    validators: [notBlank, Validators.maxLength(MAX_TITLE_LENGTH)],
  });

  protected save(): void {
    if (this.title.valid) this.ref.close(this.title.value.trim());
  }
}
