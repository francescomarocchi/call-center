import { useTranslation } from 'react-i18next';

type Props = {
  value: string;
  size?: 'sm' | 'md';
  className?: string;
};

const EU_STAR_PATH =
  'M0,-4 L1.18,-1.24 L4.12,-1.24 L1.76,0.48 L2.65,3.32 L0,1.55 L-2.65,3.32 L-1.76,0.48 L-4.12,-1.24 L-1.18,-1.24 Z';

function euStars() {
  return Array.from({ length: 12 }, (_, index) => {
    const angle = (index / 12) * Math.PI * 2 - Math.PI / 2;
    const x = 13.5 + Math.cos(angle) * 7.6;
    const y = 11.2 + Math.sin(angle) * 7.6;
    return (
      <path
        key={index}
        d={EU_STAR_PATH}
        transform={`translate(${x.toFixed(2)} ${y.toFixed(2)}) scale(0.46)`}
      />
    );
  });
}

export function formatPlateNumber(value: string): string {
  const compact = value.toUpperCase().replace(/[^A-Z0-9]/g, '');
  if (/^[A-Z]{2}\d{3}[A-Z]{2}$/.test(compact)) {
    return `${compact.slice(0, 2)} ${compact.slice(2, 5)} ${compact.slice(5)}`;
  }
  return value.toUpperCase().trim();
}

export function LicensePlate({ value, size = 'md', className = '' }: Props) {
  const { t } = useTranslation();
  const number = formatPlateNumber(value);
  return (
    <span
      className={`cc-plate cc-plate-${size}${className ? ` ${className}` : ''}`}
      role="img"
      aria-label={t('licensePlate.aria', { number })}
    >
      <span className="cc-plate-band" aria-hidden="true">
        <svg viewBox="0 0 27 34" focusable="false">
          <g fill="#ffd700">{euStars()}</g>
          <text
            x="13.5"
            y="29"
            textAnchor="middle"
            fill="#ffffff"
            fontFamily="Arial, sans-serif"
            fontSize="12"
            fontWeight="700"
          >
            I
          </text>
        </svg>
      </span>
      <span className="cc-plate-number">{number}</span>
      <span className="cc-plate-band cc-plate-band-right" aria-hidden="true" />
    </span>
  );
}
