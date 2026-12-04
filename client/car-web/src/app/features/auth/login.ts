import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ApiProblem, toProblem } from '../../core/http/api-problem';
import { ProblemAlert } from '../../shared/problem-alert';

@Component({
  selector: 'car-login',
  imports: [ReactiveFormsModule, ProblemAlert],
  template: `
    <section class="card narrow">
      <h1>Sign in to CAR</h1>
      <p class="muted">Corrective Action Requests · local demo with synthetic Acme Rockets data</p>
      <car-problem-alert [problem]="problem()" />
      <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <label for="email">Email</label>
        <input id="email" type="email" formControlName="email" autocomplete="username" required
               [attr.aria-invalid]="form.controls.email.invalid && form.controls.email.touched" />
        <label for="password">Password</label>
        <input id="password" type="password" formControlName="password" autocomplete="current-password" required
               [attr.aria-invalid]="form.controls.password.invalid && form.controls.password.touched" />
        <button type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
    </section>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly busy = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  async submit(): Promise<void> {
    this.form.markAllAsTouched();
    if (this.form.invalid) {
      this.problem.set({ status: 400, code: 'client', title: 'Enter your email and password.', errors: {} });
      return;
    }
    this.busy.set(true);
    this.problem.set(null);
    try {
      const user = await this.auth.login(this.form.value.email!, this.form.value.password!);
      const target = user.effectiveRoles.length ? (this.route.snapshot.queryParamMap.get('returnUrl') ?? '/dashboard') : '/unauthorized';
      await this.router.navigateByUrl(target.startsWith('/') ? target : '/dashboard');
    } catch (e) {
      this.problem.set(toProblem(e));
    } finally {
      this.busy.set(false);
    }
  }
}
