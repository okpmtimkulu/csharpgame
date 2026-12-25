import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Live } from '../core/live';
import { Icon } from '../ui/icon';
import { PhoneCards, PhoneRewards, PhoneTap } from './cards';
import { PhoneHome } from './home';
import { PhoneApprovals, PhoneBeneficiaries, PhonePay, PhoneTransactions, PhoneTransfer, PhoneVouchers } from './move';
import { PhoneState, Tab, features, keyOf } from './state';
import { PhoneForex, PhoneInsights, PhoneInvestments, PhoneLoans } from './wealth';
import { PhoneCallback, PhoneMessages, PhoneOnboarding, PhoneProfile, PhoneStatements } from './you';

const tabs: { id: Tab | 'home'; title: string; icon: string }[] = [
  { id: 'home', title: 'Home', icon: 'home' },
  { id: 'move', title: 'Move', icon: 'swap' },
  { id: 'cards', title: 'Cards', icon: 'card' },
  { id: 'wealth', title: 'Wealth', icon: 'chart' },
  { id: 'you', title: 'You', icon: 'user' },
];

/** The banking app. Everything on it calls endpoints that the player wrote. */
@Component({
  selector: 'gl-phone',
  imports: [
    Icon, RouterLink, PhoneHome, PhoneTransactions, PhoneTransfer, PhonePay, PhoneBeneficiaries, PhoneApprovals, PhoneVouchers, PhoneCards, PhoneTap, PhoneRewards,
    PhoneInvestments, PhoneForex, PhoneLoans, PhoneInsights, PhoneProfile, PhoneMessages, PhoneStatements, PhoneCallback, PhoneOnboarding,
  ],
  template: `
    <div class="phone" role="region" aria-label="The banking app">
      @if (!phone.awake()) {
        <div class="glass off">
          <div>
            <img src="mark.svg" alt="" width="72" height="72">
            <p>The app has no bank to talk to.</p>
            <a class="btn go" routerLink="/ticket/health">Write the first endpoint</a>
          </div>
        </div>
      } @else {
        <div class="glass">
          <div class="status"><span>{{ time() }}</span><span>Kestrel</span></div>
          <div class="body" tabindex="-1">
            @if (feature(); as f) { <div class="top"><button type="button" (click)="phone.go(f.tab)" aria-label="Back"><gl-icon name="back"/></button><h2>{{ f.title }}</h2></div> }
            @switch (phone.screen()) {
              @case ('home') {
                @if (phone.has()('home')) { <gl-phone-home/> }
                @else { <div class="splash"><img src="mark.svg" alt="" width="84" height="84"><h2>Kestrel</h2><p>The bank is up. There are no accounts to show yet.</p></div> }
              }
              @case ('transactions') { <gl-phone-transactions/> }
              @case ('transfer') { <gl-phone-transfer/> }
              @case ('pay') { <gl-phone-pay/> }
              @case ('beneficiaries') { <gl-phone-beneficiaries/> }
              @case ('approvals') { <gl-phone-approvals/> }
              @case ('vouchers') { <gl-phone-vouchers/> }
              @case ('card-list') { <gl-phone-cards/> }
              @case ('tap') { <gl-phone-tap/> }
              @case ('rewards') { <gl-phone-rewards/> }
              @case ('investments') { <gl-phone-investments/> }
              @case ('forex') { <gl-phone-forex/> }
              @case ('loans') { <gl-phone-loans/> }
              @case ('insights') { <gl-phone-insights/> }
              @case ('profile') { <gl-phone-profile/> }
              @case ('messages') { <gl-phone-messages/> }
              @case ('statements') { <gl-phone-statements/> }
              @case ('callback') { <gl-phone-callback/> }
              @case ('onboarding') { <gl-phone-onboarding/> }
              @default {
                <h2>{{ tab()?.title }}</h2>
                <div class="sheet">
                  @for (f of menu(); track f.id) {
                    @if (phone.has()(f.id)) {
                      <button class="line" type="button" (click)="phone.go(f.id)"><span class="row"><gl-icon [name]="f.icon"/>{{ f.title }}@if (live.fresh().has('phone:' + keyOf(f.id))) { <i class="dot" title="New"></i> }</span><gl-icon name="next"/></button>
                    } @else {
                      <div class="line locked"><span class="row"><gl-icon name="lock"/>{{ f.title }}</span><small>Ticket {{ live.quest(f.quest)?.number }}</small></div>
                    }
                  }
                </div>
              }
            }
          </div>
          <nav class="tabs" aria-label="Banking app">
            @for (t of tabs; track t.id) {
              <button type="button" [attr.aria-current]="here() === t.id ? 'page' : null" (click)="phone.go(t.id)"><gl-icon [name]="t.icon"/>{{ t.title }}@if (news().has(t.id)) { <i class="dot"></i> }</button>
            }
          </nav>
        </div>
      }
    </div>`,
  styles: `
    :host { display: block; height: 100%; }
    .off { display: grid; place-items: center; background: #161e25; color: #a3b5c2; text-align: center; color-scheme: dark; }
    .off div { display: grid; gap: 1.1rem; justify-items: center; padding: 2rem; }
    .off img { opacity: .8; }
    .off .btn { white-space: normal; }
    .splash { display: grid; justify-items: center; align-content: center; gap: .4rem; min-height: 480px; text-align: center; color: var(--soft); }
    .splash h2 { color: var(--text); font-size: 1.9rem; margin: .2rem; }
    .row { display: inline-flex; align-items: center; gap: .7rem; font-weight: 550; }
    .locked { color: #7d8e9b; }
  `,
})
export class Phone {
  protected readonly phone = inject(PhoneState);
  protected readonly live = inject(Live);
  protected readonly tabs = tabs;
  protected readonly keyOf = keyOf;
  protected readonly tab = computed(() => tabs.find(t => t.id === this.phone.screen()));
  protected readonly feature = computed(() => features.find(f => f.id === this.phone.screen()));
  protected readonly here = computed(() => this.tab()?.id ?? this.feature()?.tab ?? 'home');
  protected readonly menu = computed(() => features.filter(f => f.tab === this.here()));
  protected readonly news = computed(() => new Set(features.filter(f => this.live.fresh().has(`phone:${keyOf(f.id)}`)).map(f => f.tab as string)));
  protected readonly time = computed(() => { this.live.heartbeat(); return new Date().toLocaleTimeString('en-ZA', { hour: '2-digit', minute: '2-digit' }); });
}
