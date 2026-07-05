import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import { localeResources } from './locale';

const resources = {
  ru: { translation: localeResources.ru },
  en: { translation: localeResources.en }
};

export function initI18n() {
  const saved = localStorage.getItem('culture') || 'ru';
  i18n.use(initReactI18next).init({
    resources,
    lng: saved,
    fallbackLng: 'ru',
    interpolation: { escapeValue: false }
  });
  return i18n;
}

export { i18n };
