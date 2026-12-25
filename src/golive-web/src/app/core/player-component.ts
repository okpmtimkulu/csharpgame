import * as common from '@angular/common';
import * as http from '@angular/common/http';
import * as core from '@angular/core';
import * as forms from '@angular/forms';
import * as rxjs from 'rxjs';
import * as tslib from 'tslib';

/** What a component written in the workbench can import. */
const packages: Record<string, unknown> = {
  '@angular/core': core, '@angular/common': common, '@angular/common/http': http, '@angular/forms': forms, rxjs, tslib,
};

/**
 * A production build of Angular drops the lists of what each module exports, because code that was compiled ahead of time
 * does not need them. Components that are compiled in the browser do, so this puts the lists back.
 */
function restoreScopes() {
  const fields = [
    forms.ɵNgNoValidate, forms.NgSelectOption, forms.ɵNgSelectMultipleOption, forms.DefaultValueAccessor, forms.NumberValueAccessor, forms.RangeValueAccessor, forms.CheckboxControlValueAccessor,
    forms.SelectControlValueAccessor, forms.SelectMultipleControlValueAccessor, forms.RadioControlValueAccessor, forms.NgControlStatus, forms.NgControlStatusGroup, forms.RequiredValidator,
    forms.CheckboxRequiredValidator, forms.MinLengthValidator, forms.MaxLengthValidator, forms.PatternValidator, forms.EmailValidator, forms.MinValidator, forms.MaxValidator,
  ];
  const scopes: [core.Type<unknown>, core.Type<unknown>[]][] = [
    [forms.FormsModule, [...fields, forms.NgModel, forms.NgModelGroup, forms.NgForm]],
    [forms.ReactiveFormsModule, [...fields, forms.FormControlDirective, forms.FormGroupDirective, forms.FormArrayDirective, forms.FormControlName, forms.FormGroupName, forms.FormArrayName]],
    [common.CommonModule, [
      common.NgClass, common.NgStyle, common.NgIf, common.NgForOf, common.NgTemplateOutlet, common.NgSwitch, common.NgSwitchCase, common.NgSwitchDefault, common.AsyncPipe, common.CurrencyPipe, common.DatePipe,
      common.DecimalPipe, common.JsonPipe, common.KeyValuePipe, common.LowerCasePipe, common.PercentPipe, common.SlicePipe, common.TitleCasePipe, common.UpperCasePipe,
    ]],
  ];
  for (const [module, exports] of scopes) (module as unknown as { ɵmod: { exports: unknown } }).ɵmod.exports = exports;
}
restoreScopes();

/** Runs the CommonJS module that the TypeScript worker made, and returns the component class it exports. */
export function instantiate(script: string, name?: string): core.Type<unknown> {
  const exports: Record<string, unknown> = {};
  const load = (id: string) => {
    if (!(id in packages)) throw new Error(`You can import from ${Object.keys(packages).filter(p => p !== 'tslib').join(', ')}, but not from ${id}.`);
    return packages[id];
  };
  // This is the player's own code, running in the player's own browser.
  new Function('require', 'exports', script)(load, exports);
  const type = name ? exports[name] : Object.values(exports).find(value => typeof value === 'function' && core.reflectComponentType(value as core.Type<unknown>));
  if (typeof type !== 'function') throw new Error(name ? `The file must export a class named ${name}.` : 'The file exports no component.');
  if (!core.reflectComponentType(type as core.Type<unknown>)) throw new Error(`${type.name} needs a @Component decorator.`);
  return type as core.Type<unknown>;
}
