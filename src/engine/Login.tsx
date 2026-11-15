import { type FormEvent, useState } from 'react';
import { useEngineStore } from './store';

export function Login() {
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
      <form className="cc-card cc-login" onSubmit={handleSubmit}>
        <div className="cc-brand">
          <span className="cc-brand-mark">MCS</span>
          <div>
            <strong>MyCarSafe · Call Center</strong>
            <small>Postazione operatore</small>
          </div>
        </div>

        <h1>Accedi</h1>
        <p className="cc-muted">
          Usa le credenziali del portale aziendale. La sessione viene validata dal backend
          contro Cognito.
        </p>

        {error ? <div className="cc-alert">{error}</div> : null}

        <label className="cc-field">
          <span>Utente</span>
          <input
            autoComplete="username"
            value={username}
            onChange={(event) => setUsername(event.target.value)}
            placeholder="nome.cognome"
          />
        </label>

        <label className="cc-field">
          <span>Password</span>
          <input
            autoComplete="current-password"
            type="password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            placeholder="••••••••"
          />
        </label>

        <button className="cc-primary" type="submit" disabled={submitting}>
          {submitting ? 'Accesso…' : 'Accedi'}
        </button>
      </form>
    </div>
  );
}
