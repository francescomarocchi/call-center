export type AppointmentSlot = {
  key: string;
  startUtc: string;
  endUtc: string;
  available: boolean;
  unavailableReason: string | null;
};

export type EligibleCarbodyshop = {
  id: number;
  name: string;
  contactName: string | null;
  contactPhone: string | null;
  contactEmail: string | null;
  address: string;
  latitude: number;
  longitude: number;
  distanceKm: number;
  durationMinutes: number;
  isAvailable: boolean;
  slots: AppointmentSlot[];
  notes: string | null;
};

export type CaseCarbodyshopsResponse = {
  caseId: number;
  customerLatitude: number | null;
  customerLongitude: number | null;
  customerAddress: string | null;
  geocodingStatus: string | null;
  geocodingError: string | null;
  maxDistanceKm: number;
  selectedCarbodyshopId: number | null;
  selectedSlotKey: string | null;
  selectionStale: boolean;
  carbodyshops: EligibleCarbodyshop[];
  warnings: string[];
};

export type Carbodyshop = {
  id: number;
  name: string;
  contactName: string | null;
  contactPhone: string | null;
  contactEmail: string | null;
  street: string;
  houseNumber: string | null;
  city: string;
  province: string | null;
  postalCode: string | null;
  country: string;
  address: string;
  latitude: number | null;
  longitude: number | null;
  geocodingProvider: string | null;
  geocodingAccuracy: string | null;
  geocodingStatus: string;
  geocodingError: string | null;
  geocodedAtUtc: string | null;
  isActive: boolean;
  notes: string | null;
  slots: unknown;
  insuranceIds: number[];
  createdAtUtc: string;
  updatedAtUtc: string;
};
