import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';

// jsdom has no object URLs; photo previews only need a stand-in address.
URL.createObjectURL ??= () => 'blob:preview';
URL.revokeObjectURL ??= () => {};

// jsdom has no scrolling and says so on every call; navigate() scrolls each new page to its top.
window.scrollTo = () => {};

// jsdom follows no links and says so too; a few tests leave a modified click on a link to the browser on purpose.
// Everything else jsdom reports still prints. (Vitest puts its jsdom on the global object.)
type Reporter = (error: Error) => void;
declare const jsdom: {
  virtualConsole: {
    listeners(event: 'jsdomError'): Reporter[];
    removeAllListeners(event: 'jsdomError'): void;
    on(event: 'jsdomError', reporter: Reporter): void;
  };
};
const reporters = jsdom.virtualConsole.listeners('jsdomError');
jsdom.virtualConsole.removeAllListeners('jsdomError');
jsdom.virtualConsole.on('jsdomError', (error) => {
  if (error.message !== 'Not implemented: navigation to another Document') {
    for (const report of reporters) report(error);
  }
});

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
  document.title = '';
});

// jsdom 31 has no <dialog> methods; enough of them for the photo viewer (Escape is the component's own key handler).
const dialog = (globalThis.HTMLDialogElement ?? HTMLElement).prototype;
dialog.showModal ??= function (this: HTMLDialogElement) {
  this.setAttribute('open', '');
};
dialog.close ??= function (this: HTMLDialogElement) {
  this.removeAttribute('open');
  this.dispatchEvent(new Event('close'));
};
