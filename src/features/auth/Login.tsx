import { type FormEvent, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { LanguageToggle } from '../../shared/components';
import { useEngineStore } from '../../shared/store';

export function Login() {
  const { t } = useTranslation();
  const signIn = useEngineStore((s) => s.signIn);
  const error = useEngineStore((s) => s.error);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (!username.trim() || !password) {
      return;
    }
    setSubmitting(true);
    await signIn(username.trim(), password);
    setSubmitting(false);
  }

  return (
    <div className="cc-centered">
      <div className="cc-auth-top">
        <LanguageToggle />
      </div>
      <form className="cc-card cc-login" onSubmit={handleSubmit}>
        <div className="cc-brand">
          <span className="cc-brand-mark">{t('app.brandMark')}</span>
          <div>
            <strong>{t('app.title')}</strong>
            <small>{t('login.station')}</small>
          </div>
        </div>

        <h1>{t('login.title')}</h1>
        <p className="cc-muted">{t('login.description')}</p>

        {error ? <div className="cc-alert">{error}</div> : null}

        <label className="cc-field">
          <span>{t('login.username')}</span>
          <input
            autoComplete="username"
            value={username}
            onChange={(event) => setUsername(event.target.value)}
            placeholder={t('login.usernamePlaceholder')}
          />
        </label>

        <label className="cc-field">
          <span>{t('login.password')}</span>
          <input
            autoComplete="current-password"
            type="password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            placeholder={t('login.passwordPlaceholder')}
          />
        </label>

        <button className="cc-primary" type="submit" disabled={submitting}>
          {submitting ? t('login.submitting') : t('login.submit')}
        </button>
      </form>
    </div>
  );
}
