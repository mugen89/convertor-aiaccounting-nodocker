// Where the app is served from: '' at the site root, e.g. '/app/convertor' under a sub-path.
// The server writes it into <base href> in index.html (SCHETI_BASE_PATH), so one build works in both places.
export const BASE_PATH = (document.querySelector('base')?.getAttribute('href') ?? '/').replace(/\/+$/, '');

/** An app-absolute path ('/api/...', '/contact') as the browser must request it. */
export const withBase = (path: string) => BASE_PATH + path;
