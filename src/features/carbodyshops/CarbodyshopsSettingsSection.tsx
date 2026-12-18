import { type FormEvent, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import {
  createCarbodyshop,
  deleteCarbodyshop,
  listCarbodyshops,
  updateCarbodyshop,
} from './api';
import type { CarbodyshopPayload } from './api';
import type { Carbodyshop, Insurance } from '../../shared/types';

type Props = {
  insurances: Insurance[];
};

type FormState = {
  name: string;
  contactName: string;
  contactPhone: string;
  contactEmail: string;
  street: string;
  houseNumber: string;
  city: string;
  province: string;
  postalCode: string;
  country: string;
  notes: string;
  isActive: boolean;
  insuranceIds: number[];
  slotsText: string;
};

const EMPTY_FORM: FormState = {
  name: '',
  contactName: '',
  contactPhone: '',
  contactEmail: '',
  street: '',
  houseNumber: '',
  city: '',
  province: '',
  postalCode: '',
  country: 'Italia',
  notes: '',
  isActive: true,
  insuranceIds: [],
  slotsText: '{\n  "openingHours": {},\n  "slots": []\n}',
};

export function CarbodyshopsSettingsSection({ insurances }: Props) {
  const { t } = useTranslation();
  const [shops, setShops] = useState<Carbodyshop[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [formOpen, setFormOpen] = useState(false);
  const [editingId, setEditingId] = useState<number | null>(null);
  const [form, setForm] = useState<FormState>(EMPTY_FORM);
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [deletingId, setDeletingId] = useState<number | null>(null);

  useEffect(() => {
    let active = true;
    listCarbodyshops()
      .then((items) => {
        if (active) {
          setShops(items);
        }
      })
      .catch((error) => {
        if (active) {
          setLoadError(errorMessage(error));
        }
      })
      .finally(() => {
        if (active) {
          setLoading(false);
        }
      });
    return () => {
      active = false;
    };
  }, []);

  function patch(partial: Partial<FormState>) {
    setSaved(false);
    setForm((current) => ({ ...current, ...partial }));
  }

  function startCreate() {
    setEditingId(null);
    setForm({ ...EMPTY_FORM, slotsText: t('settings.carbodyshops.slotsTemplate') });
    setFormError(null);
    setFormOpen(true);
  }

  function startEdit(shop: Carbodyshop) {
    setEditingId(shop.id);
    setForm({
      name: shop.name,
      contactName: shop.contactName ?? '',
      contactPhone: shop.contactPhone ?? '',
      contactEmail: shop.contactEmail ?? '',
      street: shop.street,
      houseNumber: shop.houseNumber ?? '',
      city: shop.city,
      province: shop.province ?? '',
      postalCode: shop.postalCode ?? '',
      country: shop.country,
      notes: shop.notes ?? '',
      isActive: shop.isActive,
      insuranceIds: shop.insuranceIds,
      slotsText: JSON.stringify(shop.slots ?? {}, null, 2),
    });
    setFormError(null);
    setFormOpen(true);
  }

  function closeForm() {
    if (saving) {
      return;
    }
    setFormOpen(false);
    setEditingId(null);
    setFormError(null);
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (saving) {
      return;
    }
    if (!form.name.trim() || !form.street.trim() || !form.city.trim()) {
      setFormError(t('settings.carbodyshops.requiredFields'));
      return;
    }

    let parsedSlots: unknown;
    try {
      parsedSlots = JSON.parse(form.slotsText);
    } catch (error) {
      setFormError(
        t('settings.carbodyshops.invalidSlots', {
          error: error instanceof Error ? error.message : String(error),
        }),
      );
      return;
    }

    const payload: CarbodyshopPayload = {
      name: form.name.trim(),
      contactName: form.contactName.trim() || null,
      contactPhone: form.contactPhone.trim() || null,
      contactEmail: form.contactEmail.trim() || null,
      street: form.street.trim(),
      houseNumber: form.houseNumber.trim() || null,
      city: form.city.trim(),
      province: form.province.trim() || null,
      postalCode: form.postalCode.trim() || null,
      country: form.country.trim() || 'Italia',
      notes: form.notes.trim() || null,
      isActive: form.isActive,
      insuranceIds: form.insuranceIds,
      slots: parsedSlots,
    };

    setSaving(true);
    setFormError(null);
    setSaved(false);
    try {
      const result =
        editingId === null
          ? await createCarbodyshop(payload)
          : await updateCarbodyshop(editingId, payload);
      setShops((current) => {
        const next =
          editingId === null
            ? [...current, result]
            : current.map((item) => (item.id === result.id ? result : item));
        return next.sort((a, b) => a.name.localeCompare(b.name));
      });
      setSaved(true);
      setFormOpen(false);
      setEditingId(null);
    } catch (error) {
      setFormError(errorMessage(error));
    } finally {
      setSaving(false);
    }
  }

  async function handleDelete(shop: Carbodyshop) {
    if (deletingId !== null) {
      return;
    }
    if (!window.confirm(t('settings.carbodyshops.confirmDelete'))) {
      return;
    }
    setDeletingId(shop.id);
    setSaved(false);
    try {
      await deleteCarbodyshop(shop.id);
      setShops((current) => current.filter((item) => item.id !== shop.id));
      if (editingId === shop.id) {
        setFormOpen(false);
        setEditingId(null);
      }
    } catch (error) {
      setLoadError(errorMessage(error));
    } finally {
      setDeletingId(null);
    }
  }

  function insuranceLabel(id: number): string {
    const insurance = insurances.find((item) => item.id === id);
    return insurance?.code ?? `#${id}`;
  }

  function geocodingLabel(shop: Carbodyshop): string {
    if (shop.geocodingStatus === 'Success') {
      return t('settings.carbodyshops.geocodingOk');
    }
    if (shop.geocodingStatus === 'Pending') {
      return t('settings.carbodyshops.geocodingPending');
    }
    return t('settings.carbodyshops.geocodingFailed');
  }

  return (
    <section className="cc-card cc-settings-card">
      <div className="cc-title-row">
        <div>
          <h2>{t('settings.carbodyshops.title')}</h2>
          <p className="cc-muted cc-small-text">{t('settings.carbodyshops.hint')}</p>
        </div>
        <button
          type="button"
          className="cc-primary cc-small"
          onClick={startCreate}
          disabled={saving}
        >
          {t('settings.carbodyshops.add')}
        </button>
      </div>

      {loadError ? <div className="cc-alert">{loadError}</div> : null}
      {saved ? (
        <div className="cc-alert cc-alert-success" role="status">
          {t('settings.carbodyshops.saved')}
        </div>
      ) : null}

      {formOpen ? (
        <form className="cc-shop-form" onSubmit={handleSubmit}>
          <h3>
            {editingId === null
              ? t('settings.carbodyshops.add')
              : t('settings.carbodyshops.edit')}
          </h3>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.carbodyshops.name')}</span>
              <input
                value={form.name}
                onChange={(event) => patch({ name: event.target.value })}
                maxLength={128}
                required
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.contactName')}</span>
              <input
                value={form.contactName}
                onChange={(event) => patch({ contactName: event.target.value })}
                maxLength={128}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.contactPhone')}</span>
              <input
                className="cc-input-mono"
                value={form.contactPhone}
                onChange={(event) => patch({ contactPhone: event.target.value })}
                maxLength={32}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.contactEmail')}</span>
              <input
                type="email"
                value={form.contactEmail}
                onChange={(event) => patch({ contactEmail: event.target.value })}
                maxLength={256}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.street')}</span>
              <input
                value={form.street}
                onChange={(event) => patch({ street: event.target.value })}
                maxLength={256}
                required
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.houseNumber')}</span>
              <input
                value={form.houseNumber}
                onChange={(event) => patch({ houseNumber: event.target.value })}
                maxLength={32}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.city')}</span>
              <input
                value={form.city}
                onChange={(event) => patch({ city: event.target.value })}
                maxLength={128}
                required
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.province')}</span>
              <input
                value={form.province}
                onChange={(event) => patch({ province: event.target.value })}
                maxLength={64}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.postalCode')}</span>
              <input
                value={form.postalCode}
                onChange={(event) => patch({ postalCode: event.target.value })}
                maxLength={16}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.country')}</span>
              <input
                value={form.country}
                onChange={(event) => patch({ country: event.target.value })}
                maxLength={64}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('settings.carbodyshops.notes')}</span>
              <input
                value={form.notes}
                onChange={(event) => patch({ notes: event.target.value })}
                maxLength={2000}
                disabled={saving}
              />
            </label>
            <label className="cc-settings-switch cc-shop-active">
              <input
                type="checkbox"
                checked={form.isActive}
                onChange={(event) => patch({ isActive: event.target.checked })}
                disabled={saving}
              />
              {t('settings.carbodyshops.active')}
            </label>
          </div>

          <div className="cc-shop-insurances">
            <span className="cc-field-label">{t('settings.carbodyshops.insurances')}</span>
            <div className="cc-shop-insurance-list">
              {insurances.map((insurance) => {
                const checked = form.insuranceIds.includes(insurance.id);
                return (
                  <label key={insurance.id} className="cc-agent-option">
                    <input
                      type="checkbox"
                      checked={checked}
                      onChange={(event) =>
                        patch({
                          insuranceIds: event.target.checked
                            ? [...form.insuranceIds, insurance.id]
                            : form.insuranceIds.filter((id) => id !== insurance.id),
                        })
                      }
                      disabled={saving}
                    />
                    <span className="cc-agent-name">
                      {insurance.code} · {insurance.name}
                    </span>
                  </label>
                );
              })}
            </div>
          </div>

          <label className="cc-field">
            <span>{t('settings.carbodyshops.slotsJson')}</span>
            <textarea
              className="cc-json-editor"
              value={form.slotsText}
              onChange={(event) => patch({ slotsText: event.target.value })}
              rows={10}
              spellCheck={false}
              disabled={saving}
            />
            <span className="cc-muted cc-small-text">
              {t('settings.carbodyshops.slotsHint')}
            </span>
          </label>

          {formError ? <div className="cc-alert">{formError}</div> : null}
          <div className="cc-settings-actions">
            <button
              type="button"
              className="cc-secondary"
              onClick={closeForm}
              disabled={saving}
            >
              {t('settings.carbodyshops.cancel')}
            </button>
            <button type="submit" className="cc-primary" disabled={saving}>
              {saving
                ? t('settings.carbodyshops.saving')
                : t('settings.carbodyshops.save')}
            </button>
          </div>
        </form>
      ) : null}

      {loading ? (
        <p className="cc-muted">{t('settings.carbodyshops.loading')}</p>
      ) : shops.length === 0 ? (
        <p className="cc-muted">{t('settings.carbodyshops.empty')}</p>
      ) : (
        <div className="cc-table-wrap">
          <table className="cc-table cc-settings-table">
            <thead>
              <tr>
                <th>{t('settings.carbodyshops.name')}</th>
                <th>{t('settings.carbodyshops.street')}</th>
                <th>{t('settings.carbodyshops.insurances')}</th>
                <th>{t('settings.carbodyshops.active')}</th>
                <th>{t('settings.carbodyshops.geocodingOk')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {shops.map((shop) => (
                <tr key={shop.id}>
                  <td>
                    <strong>{shop.name}</strong>
                    {shop.contactPhone ? (
                      <small className="cc-mono">{shop.contactPhone}</small>
                    ) : null}
                  </td>
                  <td>{shop.address}</td>
                  <td>
                    {shop.insuranceIds.map((id) => (
                      <span key={id} className="cc-badge">
                        {insuranceLabel(id)}
                      </span>
                    ))}
                  </td>
                  <td>
                    <span
                      className={`cc-badge ${shop.isActive ? 'cc-badge-ok' : 'cc-badge-muted'}`}
                    >
                      {shop.isActive
                        ? t('settings.carbodyshops.active')
                        : t('carbodyshops.unavailable')}
                    </span>
                  </td>
                  <td>
                    <span
                      className={`cc-badge ${
                        shop.geocodingStatus === 'Success'
                          ? 'cc-badge-ok'
                          : 'cc-badge-warn'
                      }`}
                      title={
                        shop.latitude !== null && shop.longitude !== null
                          ? t('settings.carbodyshops.coordinates', {
                              lat: shop.latitude.toFixed(4),
                              lng: shop.longitude.toFixed(4),
                            })
                          : shop.geocodingError ?? undefined
                      }
                    >
                      {geocodingLabel(shop)}
                    </span>
                  </td>
                  <td>
                    <div className="cc-shop-row-actions">
                      <button
                        type="button"
                        className="cc-link cc-small"
                        onClick={() => startEdit(shop)}
                        disabled={saving}
                      >
                        {t('settings.carbodyshops.edit')}
                      </button>
                      <button
                        type="button"
                        className="cc-link cc-small"
                        onClick={() => void handleDelete(shop)}
                        disabled={deletingId !== null || saving}
                      >
                        {t('settings.carbodyshops.delete')}
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
