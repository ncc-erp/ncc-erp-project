import { SecurityContext } from '@angular/core';
import { DomSanitizer } from '@angular/platform-browser';

/**
 * Cleans stored rich text (notes, guidelines, checklist details...) before it is rendered with [innerHTML].
 *
 * Tags, attributes and URLs are cleaned by Angular's own sanitizer, so scripts, event handlers
 * (onerror, onclick...) and javascript: URLs are removed. Angular's sanitizer also drops every style
 * attribute, which would lose the formatting users set in the editor (colors, alignment, table borders).
 * So inline styles are taken out first, filtered against ALLOWED_STYLE_PROPERTIES, and put back on the
 * elements that survive Angular's sanitizer.
 */

// CSS properties that only change how text and boxes look. Each entry also allows its longhands
// ('border' allows 'border-top-width'...), except those in FORBIDDEN_STYLE_PROPERTIES.
// Properties that can load resources (background-image, list-style-image, cursor, content...) or move content
// over the rest of the page (position, top, z-index...) are left out on purpose.
const ALLOWED_STYLE_PROPERTIES = [
  'color',
  'background-color',
  'font',
  'text-align',
  'text-decoration',
  'text-indent',
  'text-transform',
  'line-height',
  'letter-spacing',
  'word-spacing',
  'word-break',
  'word-wrap',
  'overflow-wrap',
  'white-space',
  'vertical-align',
  'direction',
  'list-style-type',
  'margin',
  'padding',
  'border',
  'width',
  'height',
  'min-width',
  'max-width',
  'min-height',
  'max-height',
  'float',
  'clear',
  'display',
  'table-layout',
];

// Can load an image from a URL.
const FORBIDDEN_STYLE_PROPERTIES = ['border-image'];

const FORBIDDEN_STYLE_VALUE = /url\s*\(|image-set\s*\(|expression\s*\(|javascript:|vbscript:|@import|behavior|binding/i;

function matchesProperty(name: string, property: string): boolean {
  return name === property || name.startsWith(property + '-');
}

function isAllowedStyleProperty(name: string): boolean {
  name = name.toLowerCase();
  return ALLOWED_STYLE_PROPERTIES.some(property => matchesProperty(name, property))
    && !FORBIDDEN_STYLE_PROPERTIES.some(property => matchesProperty(name, property));
}

/** Returns the allowed part of an inline style attribute, as normalized by the browser's CSS parser. */
function filterStyle(doc: Document, rawStyle: string): string {
  if (!rawStyle) {
    return '';
  }
  const parsed = doc.createElement('span');
  parsed.setAttribute('style', rawStyle);
  const filtered = doc.createElement('span');
  for (let i = 0; i < parsed.style.length; i++) {
    const name = parsed.style.item(i);
    const value = parsed.style.getPropertyValue(name);
    if (!isAllowedStyleProperty(name) || !value || FORBIDDEN_STYLE_VALUE.test(value)) {
      continue;
    }
    filtered.style.setProperty(name, value, parsed.style.getPropertyPriority(name));
  }
  return filtered.getAttribute('style') || '';
}

export function sanitizeRichHtml(sanitizer: DomSanitizer, value: any): string {
  if (value === null || value === undefined || value === '') {
    return '';
  }

  // DOMParser builds an inert document: nothing in it is loaded or run while it is inspected.
  const parser = new DOMParser();
  const doc = parser.parseFromString(String(value), 'text/html');

  // Mark each styled element with a random class (Angular keeps class attributes) and keep its filtered style aside.
  const markerPrefix = 'prj-safe-style-' + Math.random().toString(36).substring(2) + '-';
  const styles: string[] = [];
  const styledElements = Array.prototype.slice.call(doc.body.querySelectorAll('[style]')) as HTMLElement[];
  styledElements.forEach(element => {
    const safeStyle = filterStyle(doc, element.getAttribute('style'));
    element.removeAttribute('style');
    if (safeStyle) {
      element.classList.add(markerPrefix + styles.length);
      styles.push(safeStyle);
    }
  });

  const sanitized = sanitizer.sanitize(SecurityContext.HTML, doc.body.innerHTML) || '';
  if (!styles.length) {
    return sanitized;
  }

  const sanitizedDoc = parser.parseFromString(sanitized, 'text/html');
  styles.forEach((style, index) => {
    const marker = markerPrefix + index;
    const markedElements = Array.prototype.slice.call(sanitizedDoc.body.getElementsByClassName(marker)) as HTMLElement[];
    markedElements.forEach(element => {
      element.classList.remove(marker);
      if (!element.classList.length) {
        element.removeAttribute('class');
      }
      element.setAttribute('style', style);
    });
  });
  return sanitizedDoc.body.innerHTML;
}
