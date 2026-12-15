import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { PipeTransform, Pipe } from '@angular/core';
import { sanitizeRichHtml } from '@shared/helpers/html-sanitizer';

/**
 * Renders stored rich text with [innerHTML]. The value often comes from other users (audit notes, weekly
 * report notes...), so it is sanitized first: scripts, event handlers and unsafe URLs are removed, while the
 * editor formatting is kept. The result is marked as trusted only because it has just been sanitized.
 */
@Pipe({ name: 'safeHtml' })
export class SafeHtmlPipe implements PipeTransform {
    constructor(private sanitized: DomSanitizer) { }
    transform(value: any): SafeHtml {
        return this.sanitized.bypassSecurityTrustHtml(sanitizeRichHtml(this.sanitized, value));
    }
}
