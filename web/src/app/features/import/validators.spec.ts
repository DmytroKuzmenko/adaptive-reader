import { FormControl } from '@angular/forms';
import { notBlank } from './validators';

describe('notBlank', () => {
  it('flags empty and whitespace-only values', () => {
    expect(notBlank(new FormControl(''))).toEqual({ blank: true });
    expect(notBlank(new FormControl(' \n\t '))).toEqual({ blank: true });
    expect(notBlank(new FormControl(null))).toEqual({ blank: true });
  });

  it('accepts text', () => {
    expect(notBlank(new FormControl(' a '))).toBeNull();
  });
});
