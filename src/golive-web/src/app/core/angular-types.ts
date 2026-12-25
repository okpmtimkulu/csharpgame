/**
 * Just enough of the types of Angular and RxJS for the editor to help with. The code runs against the real packages;
 * these declarations only drive completion and error messages.
 */
export const typings: Record<string, string> = {
  '@angular/core': `
export interface Type<T> extends Function { new (...args: any[]): T }
export interface Signal<T> { (): T }
export interface WritableSignal<T> extends Signal<T> { set(value: T): void; update(change: (value: T) => T): void; asReadonly(): Signal<T> }
/** Holds a value. Read it by calling it. Templates follow the signals they read. */
export declare function signal<T>(initial: T): WritableSignal<T>;
/** A value that is worked out from other signals, and follows them. */
export declare function computed<T>(work: () => T): Signal<T>;
/** Runs again whenever a signal it reads changes. */
export declare function effect(work: (onCleanup: (fn: () => void) => void) => void): { destroy(): void };
export declare function untracked<T>(work: () => T): T;
/** Asks Angular for a service, such as HttpClient. Works in fields and constructors. */
export declare function inject<T>(token: abstract new (...args: any[]) => T): T;
export declare function inject<T>(token: InjectionToken<T>): T;
export declare class InjectionToken<T> { constructor(name: string); private readonly _t: T }
export interface ComponentOptions { selector?: string; standalone?: boolean; imports?: readonly any[]; providers?: readonly any[]; template?: string; styles?: string | string[]; changeDetection?: ChangeDetectionStrategy; host?: Record<string, string> }
export declare enum ChangeDetectionStrategy { OnPush = 0, Default = 1 }
/** Marks a class as a component, with its template and styles. */
export declare function Component(options: ComponentOptions): ClassDecorator;
export declare function Injectable(options?: { providedIn?: 'root' }): ClassDecorator;
export declare function Pipe(options: { name: string; pure?: boolean }): ClassDecorator;
export declare function Directive(options: { selector?: string; host?: Record<string, string> }): ClassDecorator;
export declare function Input(options?: any): PropertyDecorator;
export declare function Output(name?: string): PropertyDecorator;
export declare class EventEmitter<T> { emit(value?: T): void; subscribe(next: (value: T) => void): { unsubscribe(): void } }
export interface OnInit { ngOnInit(): void }
export interface OnDestroy { ngOnDestroy(): void }
export interface PipeTransform { transform(value: any, ...args: any[]): any }
export declare abstract class DestroyRef { abstract onDestroy(work: () => void): () => void }
export declare abstract class ChangeDetectorRef { abstract markForCheck(): void; abstract detectChanges(): void }
export declare class ElementRef<T = any> { nativeElement: T }
`,
  '@angular/common': `
/** {{ amount | currency:'ZAR':'R ' }} */
export declare class CurrencyPipe { transform(value: number | string | null, code?: string, display?: string, digits?: string): string | null }
export declare class DatePipe { transform(value: Date | string | number | null, format?: string): string | null }
export declare class DecimalPipe { transform(value: number | string | null, digits?: string): string | null }
export declare class AsyncPipe { transform<T>(value: import('rxjs').Observable<T> | null): T | null }
export declare class CommonModule {}
export declare class NgClass {}
export declare class NgStyle {}
export declare class NgIf {}
export declare class NgFor {}
export declare class NgForOf {}
`,
  '@angular/common/http': `
import { Observable } from 'rxjs';
export interface HttpOptions { headers?: HttpHeaders | Record<string, string | string[]>; params?: HttpParams | Record<string, string | number | boolean> }
/** Sends requests. Nothing is sent until you subscribe. */
export declare class HttpClient {
  get<T>(url: string, options?: HttpOptions): Observable<T>;
  post<T>(url: string, body: unknown, options?: HttpOptions): Observable<T>;
  put<T>(url: string, body: unknown, options?: HttpOptions): Observable<T>;
  patch<T>(url: string, body: unknown, options?: HttpOptions): Observable<T>;
  delete<T>(url: string, options?: HttpOptions): Observable<T>;
}
export declare class HttpHeaders { constructor(headers?: Record<string, string>); set(name: string, value: string): HttpHeaders; get(name: string): string | null }
export declare class HttpParams { constructor(options?: { fromObject?: Record<string, string | number | boolean> }); set(name: string, value: string | number): HttpParams }
export declare class HttpErrorResponse extends Error { readonly status: number; readonly statusText: string; readonly url: string | null; /** The body of the answer. */ readonly error: any }
`,
  '@angular/forms': `
import { Observable } from 'rxjs';
export type ValidatorFn = (control: AbstractControl) => Record<string, any> | null;
export declare class Validators {
  static required: ValidatorFn; static email: ValidatorFn;
  static min(min: number): ValidatorFn; static max(max: number): ValidatorFn; static minLength(n: number): ValidatorFn; static maxLength(n: number): ValidatorFn; static pattern(p: string | RegExp): ValidatorFn;
}
export declare abstract class AbstractControl<T = any> {
  readonly value: T; readonly valid: boolean; readonly invalid: boolean; readonly touched: boolean; readonly dirty: boolean; readonly errors: Record<string, any> | null; readonly valueChanges: Observable<T>;
  enable(): void; disable(): void; markAsTouched(): void; markAllAsTouched(): void; updateValueAndValidity(): void;
}
export declare class FormControl<T = any> extends AbstractControl<T> { constructor(value?: T, options?: ValidatorFn | ValidatorFn[] | { nonNullable?: boolean; validators?: ValidatorFn | ValidatorFn[] }); setValue(value: T): void; patchValue(value: T): void; reset(value?: T): void }
export declare class FormGroup<C extends Record<string, AbstractControl> = any> extends AbstractControl<{ [K in keyof C]: C[K]['value'] }> {
  constructor(controls: C); readonly controls: C; get(name: string): AbstractControl | null; getRawValue(): { [K in keyof C]: C[K]['value'] };
  setValue(value: { [K in keyof C]: C[K]['value'] }): void; patchValue(value: Partial<{ [K in keyof C]: C[K]['value'] }>): void; reset(value?: Partial<{ [K in keyof C]: C[K]['value'] }>): void;
}
type Widen<T> = T extends string ? string : T extends number ? number : T extends boolean ? boolean : T;
type ControlsOf<T> = { [K in keyof T]: T[K] extends AbstractControl ? T[K] : T[K] extends readonly [infer V, ...any[]] ? FormControl<Widen<V>> : FormControl<Widen<T[K]>> };
export declare class FormBuilder { group<T extends Record<string, any>>(controls: T): FormGroup<ControlsOf<T>>; control<T>(value: T, validators?: ValidatorFn | ValidatorFn[]): FormControl<T>; readonly nonNullable: NonNullableFormBuilder }
/** Like FormBuilder, but reset() goes back to the first values instead of null. */
export declare class NonNullableFormBuilder { group<T extends Record<string, any>>(controls: T): FormGroup<ControlsOf<T>>; control<T>(value: T, validators?: ValidatorFn | ValidatorFn[]): FormControl<T> }
export declare class ReactiveFormsModule {}
export declare class FormsModule {}
`,
  rxjs: `
export interface Subscription { unsubscribe(): void }
export interface Observer<T> { next?: (value: T) => void; error?: (error: any) => void; complete?: () => void }
export type Operator<A, B> = (source: Observable<A>) => Observable<B>;
export declare class Observable<T> {
  subscribe(next?: ((value: T) => void) | Observer<T>): Subscription;
  pipe(): Observable<T>;
  pipe<A>(a: Operator<T, A>): Observable<A>;
  pipe<A, B>(a: Operator<T, A>, b: Operator<A, B>): Observable<B>;
  pipe<A, B, C>(a: Operator<T, A>, b: Operator<A, B>, c: Operator<B, C>): Observable<C>;
}
export declare class Subject<T> extends Observable<T> { next(value: T): void; complete(): void }
export declare class BehaviorSubject<T> extends Subject<T> { constructor(value: T); readonly value: T }
export declare function of<T>(...values: T[]): Observable<T>;
export declare function firstValueFrom<T>(source: Observable<T>): Promise<T>;
export declare function map<A, B>(change: (value: A) => B): Operator<A, B>;
export declare function tap<A>(look: ((value: A) => void) | Observer<A>): Operator<A, A>;
export declare function filter<A>(keep: (value: A) => boolean): Operator<A, A>;
export declare function switchMap<A, B>(next: (value: A) => Observable<B>): Operator<A, B>;
export declare function exhaustMap<A, B>(next: (value: A) => Observable<B>): Operator<A, B>;
export declare function catchError<A, B>(handle: (error: any) => Observable<B>): Operator<A, A | B>;
export declare function finalize<A>(work: () => void): Operator<A, A>;
export declare function retry<A>(count?: number): Operator<A, A>;
`,
};
