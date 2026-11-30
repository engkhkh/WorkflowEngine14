import i18n from './data/i18n.json';

export type Lang = 'en' | 'ar' | 'fr' | 'es' | 'ur' | 'de' | 'it';
/** UI languages with their own names. Data labels (module/field names) exist in English and Arabic only. */
export const LANGS: { code: Lang; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'ar', name: 'العربية' }, { code: 'fr', name: 'Français' }, { code: 'es', name: 'Español' },
  { code: 'ur', name: 'اردو' }, { code: 'de', name: 'Deutsch' }, { code: 'it', name: 'Italiano' },
];
const dict = i18n as Record<Lang, Record<string, string>>;

export function translate(lang: Lang, key: string, vars?: Record<string, string>): string {
  let s = dict[lang]?.[key] ?? dict.en[key] ?? key;
  if (vars) for (const [k, v] of Object.entries(vars)) s = s.replace('{' + k + '}', v);
  return s;
}
