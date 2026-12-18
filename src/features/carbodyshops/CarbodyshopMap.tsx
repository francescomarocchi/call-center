import { useEffect, useRef } from 'react';
import L from 'leaflet';
import 'leaflet/dist/leaflet.css';
import type { EligibleCarbodyshop } from '../../shared/types';

type Props = {
  customerLatitude: number;
  customerLongitude: number;
  shops: EligibleCarbodyshop[];
  selectedId: number | null;
  onSelectShop: (shop: EligibleCarbodyshop) => void;
  ariaLabel: string;
};

const OSM_TILES = 'https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png';
const OSM_ATTRIBUTION = '&copy; OpenStreetMap contributors';

export function CarbodyshopMap({
  customerLatitude,
  customerLongitude,
  shops,
  selectedId,
  onSelectShop,
  ariaLabel,
}: Props) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<L.Map | null>(null);
  const layerRef = useRef<L.LayerGroup | null>(null);

  useEffect(() => {
    if (!containerRef.current || mapRef.current) {
      return;
    }
    const map = L.map(containerRef.current, {
      zoomControl: true,
      scrollWheelZoom: false,
    }).setView([customerLatitude, customerLongitude], 11);
    L.tileLayer(OSM_TILES, {
      attribution: OSM_ATTRIBUTION,
      maxZoom: 19,
    }).addTo(map);
    layerRef.current = L.layerGroup().addTo(map);
    mapRef.current = map;

    const resizeObserver = new ResizeObserver(() => {
      map.invalidateSize();
    });
    resizeObserver.observe(containerRef.current);

    return () => {
      resizeObserver.disconnect();
      map.remove();
      mapRef.current = null;
      layerRef.current = null;
    };
    // The map is created once; markers/bounds are updated in the effect below.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    const layer = layerRef.current;
    if (!map || !layer) {
      return;
    }

    layer.clearLayers();
    const points: L.LatLngExpression[] = [];

    const customerIcon = L.divIcon({
      className: 'cc-map-marker cc-map-marker-customer',
      html: '<span>C</span>',
      iconSize: [28, 28],
      iconAnchor: [14, 14],
    });
    const customerMarker = L.marker([customerLatitude, customerLongitude], {
      icon: customerIcon,
      zIndexOffset: 1000,
    });
    customerMarker.bindTooltip(ariaLabel);
    customerMarker.addTo(layer);
    points.push([customerLatitude, customerLongitude]);

    shops.forEach((shop, index) => {
      const selected = selectedId === shop.id;
      const icon = L.divIcon({
        className: `cc-map-marker${selected ? ' is-selected' : ''}${
          shop.isAvailable ? '' : ' is-unavailable'
        }`,
        html: `<span>${index + 1}</span>`,
        iconSize: [28, 28],
        iconAnchor: [14, 14],
      });
      const marker = L.marker([shop.latitude, shop.longitude], {
        icon,
        zIndexOffset: selected ? 800 : 0,
      });
      marker.bindTooltip(`${index + 1}. ${shop.name} · ${formatKm(shop.distanceKm)} km`);
      marker.on('click', () => onSelectShop(shop));
      marker.addTo(layer);
      points.push([shop.latitude, shop.longitude]);
    });

    if (points.length > 0) {
      const bounds = L.latLngBounds(points);
      map.fitBounds(bounds, { padding: [32, 32], maxZoom: 14 });
    }

    const resizeTimer = window.setTimeout(() => map.invalidateSize(), 0);
    return () => window.clearTimeout(resizeTimer);
  }, [
    customerLatitude,
    customerLongitude,
    shops,
    selectedId,
    onSelectShop,
    ariaLabel,
  ]);

  return (
    <div
      ref={containerRef}
      className="cc-shop-map"
      role="application"
      aria-label={ariaLabel}
    />
  );
}

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}
