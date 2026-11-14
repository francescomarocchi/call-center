import { useCallback, useEffect, useRef, useState } from 'react';
import {
  answerOperatorPrompt,
  subscribeOperatorPrompts,
  type OperatorPrompt,
} from '../api';
import { apiBaseUrl } from './apiBase';

export interface OperatorPromptController {
  /** Oldest unanswered prompt; additional prompts wait in a queue. */
  prompt: OperatorPrompt | null;
  pending: number;
  submitting: boolean;
  error: string | null;
  answer: (value: string) => Promise<void>;
}

/**
 * Subscribes the workspace to prompts triggered externally on the BFF.
 *
 * The server re-sends unanswered prompts after a reconnect, so this hook only
 * needs to keep local state and remove entries when the server closes them.
 */
export function useOperatorPrompt(): OperatorPromptController {
  const [queue, setQueue] = useState<OperatorPrompt[]>([]);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submittingRef = useRef(false);

  useEffect(() => {
    return subscribeOperatorPrompts(apiBaseUrl(), (event) => {
      if (event.type === 'prompt') {
        setQueue((current) => {
          const index = current.findIndex(
            (item) => item.requestId === event.prompt.requestId,
          );
          if (index === -1) return [...current, event.prompt];
          const next = [...current];
          next[index] = event.prompt;
          return next;
        });
        return;
      }

      setQueue((current) =>
        current.filter((item) => item.requestId !== event.requestId),
      );
      setError(null);
    });
  }, []);

  // Safety net for expired prompts whose close event was lost while offline.
  useEffect(() => {
    if (queue.length === 0) return;

    const now = Date.now();
    const deadlines = queue
      .map((item) => Date.parse(item.expiresAt))
      .filter((value) => Number.isFinite(value));
    if (deadlines.length === 0) return;

    const nextDeadline = Math.min(...deadlines);
    const timer = setTimeout(
      () => {
        setQueue((current) =>
          current.filter((item) => Date.parse(item.expiresAt) > Date.now()),
        );
      },
      Math.max(nextDeadline - now, 0) + 250,
    );

    return () => clearTimeout(timer);
  }, [queue]);

  const answer = useCallback(
    async (value: string) => {
      const prompt = queue[0];
      if (!prompt || submittingRef.current) return;

      submittingRef.current = true;
      setSubmitting(true);
      setError(null);

      try {
        await answerOperatorPrompt(apiBaseUrl(), prompt.requestId, value);
        setQueue((current) =>
          current.filter((item) => item.requestId !== prompt.requestId),
        );
      } catch (err) {
        setError(
          err instanceof Error ? err.message : 'Invio della risposta non riuscito.',
        );
      } finally {
        submittingRef.current = false;
        setSubmitting(false);
      }
    },
    [queue],
  );

  return {
    prompt: queue[0] ?? null,
    pending: queue.length,
    submitting,
    error,
    answer,
  };
}
