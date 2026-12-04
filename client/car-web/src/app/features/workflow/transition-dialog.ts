import { Component, ElementRef, input, output, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { FIELD_LABELS, TransitionOption } from '../../core/api/api-models';

/** Confirmation dialog for a workflow transition (native <dialog>: focus trap and Esc handled by the browser). */
@Component({
  selector: 'car-transition-dialog',
  imports: [FormsModule],
  template: `
    <dialog #dlg aria-labelledby="dlg-title" (close)="comment = ''">
      @if (option(); as o) {
        <form method="dialog" (ngSubmit)="confirm()">
          <h2 id="dlg-title">{{ o.label }}</h2>
          @if (o.missingFields.length) {
            <div class="alert" role="alert">
              Fill in before continuing:
              <ul>@for (f of o.missingFields; track f) { @if (f !== 'comment') { <li>{{ label(f) }}</li> } }</ul>
            </div>
          }
          @if (o.requiresComment) {
            <label for="t-comment">Comment (required)</label>
            <textarea id="t-comment" name="comment" rows="4" maxlength="2000" required [(ngModel)]="comment"></textarea>
          }
          <div class="actions">
            <button type="submit" [disabled]="o.requiresComment && !comment.trim()">Confirm</button>
            <button type="button" class="secondary" (click)="close()">Cancel</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class TransitionDialog {
  readonly option = input<TransitionOption | null>(null);
  readonly confirmed = output<{ option: TransitionOption; comment: string | null }>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected comment = '';

  open(): void {
    this.comment = '';
    this.dialog().nativeElement.showModal();
  }

  close(): void {
    this.dialog().nativeElement.close();
  }

  protected label(f: string): string {
    return FIELD_LABELS[f] ?? f;
  }

  protected confirm(): void {
    const o = this.option();
    if (!o) return;
    this.confirmed.emit({ option: o, comment: o.requiresComment ? this.comment.trim() : null });
    this.close();
  }
}
