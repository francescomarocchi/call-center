import type { AgendaCase, CallHistoryEntry, Operator } from './types';

export const operator: Operator = {
  name: 'Giulia Ferri',
  initials: 'GF',
  extension: '201',
  team: 'Car Body Center · Milano',
  presence: 'available',
};

/** Today's agenda slots. A real scheduler would come from the BFF. */
function at(hour: number, minute: number): string {
  const start = new Date();
  start.setHours(hour, minute, 0, 0);
  return start.toISOString();
}

const BODY_SHOP = {
  name: 'Car Body Center Milano',
  address: 'Via Alessandro Volta 42, Milano',
  distanceKm: 4.2,
  nextSlot: 'Oggi, 14:30',
  benefits: [
    'Pratica gestita direttamente con l’assicurazione',
    'Auto sostitutiva gratuita per tutta la durata',
    'Ritiro e riconsegna a domicilio',
    'Garanzia 24 mesi sulla riparazione',
  ],
};

export const seedAgenda: AgendaCase[] = [
  {
    id: 'CASE-2026-0841',
    scheduledAt: at(9, 0),
    durationMinutes: 15,
    priority: 'alta',
    status: 'todo',
    customer: {
      name: 'Mario Rossi',
      phone: '+393466932939',
      email: 'mario.rossi@example.it',
      address: 'Via Padova 18, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Fiat',
      model: '500X',
      plate: 'FN482KP',
      year: 2021,
      color: 'Grigio',
    },
    claim: {
      insurer: 'Aurora Assicurazioni',
      policy: 'POL-88421',
      claimNumber: 'SIN-2026-7741',
      reportedAt: '10/11/2026',
      damage: 'Urti posteriori: paraurti, portellone e sensore di parcheggio.',
      estimate: 2850,
      deductible: 250,
    },
    bodyShop: BODY_SHOP,
    notes:
      'Il perito è già passato. Il cliente ha chiesto di essere ricontattato nel pomeriggio e non ha ancora scelto l’officina.',
    script: [
      'Presentati come Car Body Center, officina convenzionata con Aurora Assicurazioni.',
      'Conferma il sinistro e ricorda che la pratica è gestita direttamente con l’assicurazione.',
      'Proponi lo slot di oggi alle 14:30 e il ritiro a domicilio.',
      'Se ha già scelto un’altra officina, chiedi il motivo e registra l’esito.',
    ],
    outcome: '',
  },
  {
    id: 'CASE-2026-0839',
    scheduledAt: at(9, 45),
    durationMinutes: 15,
    priority: 'normale',
    status: 'todo',
    customer: {
      name: 'Elena Bianchi',
      phone: '+393471240088',
      email: 'elena.bianchi@example.it',
      address: 'Corso Sempione 71, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Volkswagen',
      model: 'Golf 8',
      plate: 'GE219RT',
      year: 2022,
      color: 'Bianco',
    },
    claim: {
      insurer: 'Punto Blu Assicurazioni',
      policy: 'POL-55209',
      claimNumber: 'SIN-2026-7718',
      reportedAt: '09/11/2026',
      damage: 'Danno laterale sinistro con ammaccatura della portiera e del parafango.',
      estimate: 1780,
      deductible: 150,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 2.8, nextSlot: 'Domani, 09:00' },
    notes:
      'Cliente al lavoro fino alle 17:00. Preferisce essere contattata sul cellulare.',
    script: [
      'Chiedi conferma del sinistro laterale e della disponibilità del veicolo.',
      'Spiega che la riparazione è coperta dalla polizza, con franchigia di 150 €.',
      'Proponi il ritiro in azienda o lo slot di domani mattina.',
    ],
    outcome: '',
  },
  {
    id: 'CASE-2026-0832',
    scheduledAt: at(10, 30),
    durationMinutes: 15,
    priority: 'alta',
    status: 'contacted',
    customer: {
      name: 'Luca Ferrari',
      phone: '+393331987654',
      email: 'luca.ferrari@example.it',
      address: 'Viale Monza 140, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Alfa Romeo',
      model: 'Tonale',
      plate: 'FT771ZX',
      year: 2023,
      color: 'Blu',
    },
    claim: {
      insurer: 'Aurora Assicurazioni',
      policy: 'POL-11987',
      claimNumber: 'SIN-2026-7699',
      reportedAt: '08/11/2026',
      damage: 'Tamponamento anteriore: paraurti, cofano e fari.',
      estimate: 4200,
      deductible: 300,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 6.1, nextSlot: 'Oggi, 16:00' },
    notes:
      'Contattato ieri: interessato, deve verificare con il datore di lavoro l’auto sostitutiva.',
    script: [
      'Riprendi la conversazione di ieri e chiedi se ha verificato l’auto sostitutiva.',
      'Conferma lo slot di oggi alle 16:00 per la perizia in officina.',
      'Ricorda che il preventivo viene inviato direttamente all’assicurazione.',
    ],
    outcome: 'Interessato · da richiamare',
  },
  {
    id: 'CASE-2026-0827',
    scheduledAt: at(11, 15),
    durationMinutes: 15,
    priority: 'normale',
    status: 'callback',
    customer: {
      name: 'Francesca Romano',
      phone: '+393390881122',
      email: 'francesca.romano@example.it',
      address: 'Via Ripamonti 95, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Toyota',
      model: 'Yaris Cross',
      plate: 'RM118CL',
      year: 2022,
      color: 'Rosso',
    },
    claim: {
      insurer: 'Nova Assicurazioni',
      policy: 'POL-77102',
      claimNumber: 'SIN-2026-7654',
      reportedAt: '05/11/2026',
      damage: 'Danno da grandine su tetto e cofano.',
      estimate: 1320,
      deductible: 100,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 3.4, nextSlot: 'Domani, 11:30' },
    notes:
      'Ha chiesto di essere richiamata dopo le 15:00. Non ha fretta di riparare.',
    script: [
      'Ricorda che il danno da grandine peggiora se il veicolo resta esposto.',
      'Spiega che la franchigia è di soli 100 € e la riparazione è tracciata.',
      'Proponi lo slot di domani alle 11:30.',
    ],
    outcome: 'Richiamare dopo le 15:00',
  },
  {
    id: 'CASE-2026-0819',
    scheduledAt: at(14, 0),
    durationMinutes: 15,
    priority: 'alta',
    status: 'todo',
    customer: {
      name: 'Andrea Greco',
      phone: '+393407773311',
      email: 'andrea.greco@example.it',
      address: 'Via Melchiorre Gioia 12, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Jeep',
      model: 'Renegade',
      plate: 'GR905AB',
      year: 2021,
      color: 'Nero',
    },
    claim: {
      insurer: 'Punto Blu Assicurazioni',
      policy: 'POL-31880',
      claimNumber: 'SIN-2026-7621',
      reportedAt: '04/11/2026',
      damage: 'Ribaltamento lieve: portiera destra, specchietto e cerchio.',
      estimate: 3650,
      deductible: 400,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 5.7, nextSlot: 'Domani, 14:00' },
    notes:
      'Nessun contatto precedente. Prima chiamata: presentazione e presa in carico della pratica.',
    script: [
      'Presentati e spiega perché lo stai contattando.',
      'Conferma i dati del sinistro e chiedi se il veicolo è marciante.',
      'Proponi lo slot di domani alle 14:00 e l’auto sostitutiva.',
    ],
    outcome: '',
  },
  {
    id: 'CASE-2026-0811',
    scheduledAt: at(14, 45),
    durationMinutes: 15,
    priority: 'normale',
    status: 'appointment',
    customer: {
      name: 'Sofia Conti',
      phone: '+393481116677',
      email: 'sofia.conti@example.it',
      address: 'Via Tortona 31, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Mini',
      model: 'Cooper',
      plate: 'MI447PT',
      year: 2020,
      color: 'Verde',
    },
    claim: {
      insurer: 'Nova Assicurazioni',
      policy: 'POL-66544',
      claimNumber: 'SIN-2026-7588',
      reportedAt: '02/11/2026',
      damage: 'Danno allo specchietto sinistro e alla fiancata.',
      estimate: 980,
      deductible: 0,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 1.9, nextSlot: 'Oggi, 17:15' },
    notes:
      'Appuntamento confermato per domani alle 09:30. Chiamata di cortesia per ricordare i documenti.',
    script: [
      'Ricorda l’appuntamento e chiedi di portare libretto e denuncia.',
      'Verifica se ha bisogno del ritiro a domicilio.',
      'Conferma il numero di telefono per il referente officina.',
    ],
    outcome: 'Appuntamento fissato',
  },
  {
    id: 'CASE-2026-0804',
    scheduledAt: at(15, 30),
    durationMinutes: 15,
    priority: 'normale',
    status: 'not-interested',
    customer: {
      name: 'Davide Marino',
      phone: '+393298887766',
      email: 'davide.marino@example.it',
      address: 'Via Washington 54, Milano',
      language: 'Italiano',
    },
    vehicle: {
      make: 'Ford',
      model: 'Puma',
      plate: 'MR332LK',
      year: 2023,
      color: 'Argento',
    },
    claim: {
      insurer: 'Aurora Assicurazioni',
      policy: 'POL-90412',
      claimNumber: 'SIN-2026-7544',
      reportedAt: '30/10/2026',
      damage: 'Graffi profondi sul paraurti posteriore.',
      estimate: 640,
      deductible: 120,
    },
    bodyShop: { ...BODY_SHOP, distanceKm: 7.3, nextSlot: 'Lunedì, 10:30' },
    notes:
      'Ha dichiarato di voler riparare autonomamente. Ha chiesto di non essere ricontattato.',
    script: [
      'Rispetta la richiesta di non essere ricontattato.',
      'Se risponde, chiedi solo conferma della chiusura della pratica.',
    ],
    outcome: 'Non interessato',
  },
];

/**
 * Demo timeline used when 3CX history is unreachable (or has no rows for the
 * number yet). The source badge in the UI makes clear when this is not 3CX.
 */
export function demoCallHistory(item: AgendaCase): CallHistoryEntry[] {
  const now = Date.now();
  const day = 86_400_000;
  const at = (daysAgo: number, hour: number, minute: number) => {
    const date = new Date(now - daysAgo * day);
    date.setHours(hour, minute, 0, 0);
    return date.toISOString();
  };

  return [
    {
      id: `${item.id}-demo-1`,
      startedAt: at(1, 16, 42),
      endedAt: at(1, 16, 44),
      direction: 'outbound',
      phone: item.customer.phone,
      operator: operator.name,
      extension: operator.extension,
      durationSeconds: 118,
      answered: true,
      outcome: item.outcome || 'Interessato · da richiamare',
      recordingId: 90412,
    },
    {
      id: `${item.id}-demo-2`,
      startedAt: at(3, 11, 8),
      endedAt: at(3, 11, 8),
      direction: 'outbound',
      phone: item.customer.phone,
      operator: 'Marco Sala',
      extension: '205',
      durationSeconds: 0,
      answered: false,
      outcome: 'Non risposta',
      recordingId: null,
    },
    {
      id: `${item.id}-demo-3`,
      startedAt: at(6, 9, 21),
      endedAt: at(6, 9, 24),
      direction: 'inbound',
      phone: item.customer.phone,
      operator: 'Elena Marchetti',
      extension: '207',
      durationSeconds: 151,
      answered: true,
      outcome: 'Richiesta informazioni',
      recordingId: 87311,
    },
  ];
}
