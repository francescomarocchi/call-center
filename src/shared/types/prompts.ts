export type PromptOption = {
  value: string;
  label: string;
};

export type OperatorPrompt = {
  requestId: string;
  title: string;
  question: string;
  options: PromptOption[];
  allowCustom: boolean;
  createdAt: string;
  expiresAt: string;
  meta?: Record<string, unknown> | null;
};
