import { useTranslation } from 'react-i18next';
import { SUPPORTED_LANGUAGES } from '../../i18n';

export function LanguageToggle() {
  const { i18n, t } = useTranslation();
  const current = i18n.resolvedLanguage ?? i18n.language;

  return (
    <div className="cc-lang-switch" role="group" aria-label={t('language.label')}>
      {SUPPORTED_LANGUAGES.map((language) => (
        <button
          key={language.code}
          type="button"
          className={current === language.code ? 'is-active' : ''}
          aria-pressed={current === language.code}
          title={t(language.labelKey)}
          onClick={() => void i18n.changeLanguage(language.code)}
        >
          {language.short}
        </button>
      ))}
    </div>
  );
}
