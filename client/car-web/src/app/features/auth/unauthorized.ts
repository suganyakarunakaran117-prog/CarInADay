import { Component, inject } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'car-unauthorized',
  template: `
    <section class="card narrow">
      <h1>No access</h1>
      <p>You are signed in{{ auth.user() ? ' as ' + auth.user()!.email : '' }}, but you don't have a CAR role.</p>
      <p>Roles are granted by an administrator. You can't request or grant them yourself.</p>
    </section>
  `,
})
export class UnauthorizedPage {
  protected readonly auth = inject(AuthService);
}
