import { createRoot, type Root } from 'react-dom/client';
import Dialer, { type DialerProps } from './components/Dialer';
import { isDialerTheme } from './theme';

/**
 * Mounts the dialer into an existing element and returns a dispose function.
 * This is the integration point for a host React/Vue/Solid/vanilla app that
 * does not want to use the custom element.
 */
export function mountDialer(target: HTMLElement, props: DialerProps = {}): () => void {
  if (!target) throw new Error('mountDialer: a target element is required.');
  const root = createRoot(target);
  root.render(<Dialer {...props} />);
  return () => root.unmount();
}

const ATTRIBUTE_PROPS = {
  'api-base-url': 'apiBaseUrl',
  title: 'title',
  subtitle: 'subtitle',
  'storage-key': 'storageKey',
  theme: 'theme',
  'theme-storage-key': 'themeStorageKey',
} as const;

type AttributeName = keyof typeof ATTRIBUTE_PROPS;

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
    static observedAttributes = Object.keys(ATTRIBUTE_PROPS);

    private root?: Root;
    private props: DialerProps = {};

    connectedCallback(): void {
      if (this.root) return;

      const shadow = this.shadowRoot ?? this.attachShadow({ mode: 'open' });
      shadow.replaceChildren();

      this.props = this.readProps();
      this.root = createRoot(shadow);
      this.render();
    }

    disconnectedCallback(): void {
      this.root?.unmount();
      this.root = undefined;
    }

    attributeChangedCallback(
      name: string,
      oldValue: string | null,
      newValue: string | null,
    ): void {
      if (oldValue === newValue) return;
      if (!(name in ATTRIBUTE_PROPS)) return;

      // Attributes can change before the element is connected; readProps()
      // merges the full current attribute set, so the next render is correct.
      this.props = { ...this.props, ...this.readProps() };
      this.render();
    }

    private render(): void {
      this.root?.render(
        <Dialer
          {...this.props}
          onCallStarted={(result) => this.emit('mycarsafe:call-started', result)}
          onError={(message) => this.emit('mycarsafe:call-error', { message })}
          onThemeChange={(next) => {
            // Mirror the selection on the host element so a shell theme
            // switcher can stay in sync, and notify listeners.
            this.setAttribute('theme', next);
            this.emit('mycarsafe:theme-change', { theme: next });
          }}
        />,
      );
    }

    private readProps(): DialerProps {
      const theme = this.readAttribute('theme');
      return {
        apiBaseUrl: this.readAttribute('api-base-url'),
        title: this.readAttribute('title'),
        subtitle: this.readAttribute('subtitle'),
        storageKey: this.readAttribute('storage-key'),
        theme: isDialerTheme(theme) ? theme : undefined,
        themeStorageKey: this.readAttribute('theme-storage-key'),
      };
    }

    private readAttribute(name: AttributeName): string | undefined {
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
