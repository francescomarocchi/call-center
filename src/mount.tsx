import { createSignal } from 'solid-js';
import { render } from 'solid-js/web';
import Dialer, { type DialerProps } from './components/Dialer';
import { isDialerTheme, type DialerTheme } from './theme';

/**
 * Mounts the dialer into an existing element and returns a dispose function.
 * This is the integration point for a host Solid/React/Vue app that does not
 * want to use the custom element.
 */
export function mountDialer(target: HTMLElement, props: DialerProps = {}): () => void {
  if (!target) throw new Error('mountDialer: a target element is required.');
  return render(() => <Dialer {...props} />, target);
}

interface AttributeSignals {
  [name: string]: (value: string | undefined) => void;
}

/**
 * Registers `<mycarsafe-dialer>` as a custom element with a Shadow DOM.
 *
 * Shadow DOM makes the widget safe to embed anywhere: its CSS cannot leak out
 * and the host page's CSS cannot leak in (except inherited properties).
 */
export function defineDialerElement(tagName = 'mycarsafe-dialer'): void {
  if (typeof window === 'undefined' || typeof customElements === 'undefined') return;
  if (customElements.get(tagName)) return;

  class MyCarSafeDialerElement extends HTMLElement {
    static observedAttributes = [
      'api-base-url',
      'title',
      'subtitle',
      'storage-key',
      'theme',
      'theme-storage-key',
    ];

    private dispose?: () => void;
    private setters: AttributeSignals = {};

    connectedCallback(): void {
      if (this.dispose) return;

      const shadow = this.shadowRoot ?? this.attachShadow({ mode: 'open' });
      shadow.replaceChildren();

      const themeAttribute = this.readAttribute('theme');
      const [apiBaseUrl, setApiBaseUrl] = createSignal(this.readAttribute('api-base-url'));
      const [title, setTitle] = createSignal(this.readAttribute('title'));
      const [subtitle, setSubtitle] = createSignal(this.readAttribute('subtitle'));
      const [storageKey, setStorageKey] = createSignal(this.readAttribute('storage-key'));
      const [theme, setTheme] = createSignal<DialerTheme | undefined>(
        isDialerTheme(themeAttribute) ? themeAttribute : undefined,
      );
      const [themeStorageKey, setThemeStorageKey] = createSignal(
        this.readAttribute('theme-storage-key'),
      );

      this.setters = {
        'api-base-url': setApiBaseUrl,
        title: setTitle,
        subtitle: setSubtitle,
        'storage-key': setStorageKey,
        theme: (value) => setTheme(isDialerTheme(value) ? value : undefined),
        'theme-storage-key': setThemeStorageKey,
      };

      this.dispose = render(
        () => (
          <Dialer
            apiBaseUrl={apiBaseUrl()}
            title={title()}
            subtitle={subtitle()}
            storageKey={storageKey()}
            theme={theme()}
            themeStorageKey={themeStorageKey()}
            onCallStarted={(result) => this.emit('mycarsafe:call-started', result)}
            onError={(message) => this.emit('mycarsafe:call-error', { message })}
            onThemeChange={(next) => {
              // Mirror the selection on the host element so a shell theme
              // switcher can stay in sync, and notify listeners.
              this.setAttribute('theme', next);
              this.emit('mycarsafe:theme-change', { theme: next });
            }}
          />
        ),
        shadow,
      );
    }

    disconnectedCallback(): void {
      this.dispose?.();
      this.dispose = undefined;
      this.setters = {};
    }

    attributeChangedCallback(
      name: string,
      oldValue: string | null,
      newValue: string | null,
    ): void {
      if (oldValue === newValue) return;
      this.setters[name]?.(newValue ?? undefined);
    }

    private readAttribute(name: string): string | undefined {
      return this.getAttribute(name) ?? undefined;
    }

    private emit(name: string, detail: unknown): void {
      this.dispatchEvent(
        new CustomEvent(name, {
          detail,
          bubbles: true,
          composed: true,
        }),
      );
    }
  }

  customElements.define(tagName, MyCarSafeDialerElement);
}
