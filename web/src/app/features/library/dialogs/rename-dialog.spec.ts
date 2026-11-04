import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { describe, expect, it, vi } from 'vitest';
import { RenameDialog } from './rename-dialog';

function render(title = 'Old title') {
  const close = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      { provide: MatDialogRef, useValue: { close } },
      { provide: MAT_DIALOG_DATA, useValue: { title } },
    ],
  });
  const fixture = TestBed.createComponent(RenameDialog);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  return { fixture, close, el, input: el.querySelector('input')!, form: el.querySelector('form')! };
}

describe('RenameDialog', () => {
  it('closes with the trimmed title when the form is submitted', () => {
    const { fixture, close, input, form } = render();
    input.value = '  New title  ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    form.dispatchEvent(new Event('submit', { cancelable: true }));

    expect(close).toHaveBeenCalledWith('New title');
  });

  it('prevents the browser from submitting the form natively', () => {
    // Regression: without a [formGroup] nothing handled the submit, so a real browser reloaded the page.
    const { form } = render();
    const submit = new Event('submit', { cancelable: true });

    form.dispatchEvent(submit);

    expect(submit.defaultPrevented).toBe(true);
  });

  it('does not close for a blank title and disables Save', () => {
    const { fixture, close, input, form, el } = render();
    input.value = '   ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    form.dispatchEvent(new Event('submit', { cancelable: true }));

    expect(close).not.toHaveBeenCalled();
    expect(el.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBe(true);
  });
});
