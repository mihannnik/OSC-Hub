import { formatLocaleString, localeResources, type LocaleCode } from './locale';

const CULTURE_KEY = 'culture';

function readCulture(): LocaleCode {
  const saved = localStorage.getItem(CULTURE_KEY);
  return saved === 'en' ? 'en' : 'ru';
}

let currentLang = readCulture();

export function getCulture(): LocaleCode {
  return currentLang;
}

export function t(key: string, params?: Record<string, string | number>): string {
  const table = localeResources[currentLang] ?? localeResources.ru;
  const fallback = localeResources.ru[key] ?? key;
  return formatLocaleString(table[key] ?? fallback, params);
}

export function applyDom(root: ParentNode = document): void {
  root.querySelectorAll<HTMLElement>('[data-i18n]').forEach(el => {
    const key = el.getAttribute('data-i18n');
    if (key) el.textContent = t(key);
  });

  root.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('[data-i18n-placeholder]').forEach(el => {
    const key = el.getAttribute('data-i18n-placeholder');
    if (key) el.placeholder = t(key);
  });

  root.querySelectorAll<HTMLElement>('[data-i18n-title]').forEach(el => {
    const key = el.getAttribute('data-i18n-title');
    if (key) el.title = t(key);
  });

  root.querySelectorAll<HTMLOptionElement>('option[data-i18n]').forEach(el => {
    const key = el.getAttribute('data-i18n');
    if (key) el.textContent = t(key);
  });

  document.documentElement.lang = currentLang;
}

export function initVanillaI18n(onChange?: () => void) {
  applyDom();

  window.addEventListener('storage', e => {
    if (e.key !== CULTURE_KEY || !e.newValue) return;
    currentLang = e.newValue === 'en' ? 'en' : 'ru';
    applyDom();
    onChange?.();
  });

  return { t, applyDom, getCulture };
}
