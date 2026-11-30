import { useSyncExternalStore } from 'react'
import type { Alert } from '../types'

const MAX_VISIBLE = 3
const AUTO_DISMISS_MS = 12_000

type Listener = () => void

let toasts: Alert[] = []
const listeners = new Set<Listener>()

function publish(next: Alert[]): void {
  toasts = next
  listeners.forEach((listener) => listener())
}

/** Avisos emergentes de alertas nuevas que llegan en vivo. */
export const toastStore = {
  get: (): Alert[] => toasts,

  push(alert: Alert): void {
    publish([alert, ...toasts.filter((toast) => toast.id !== alert.id)].slice(0, MAX_VISIBLE))
    setTimeout(() => toastStore.dismiss(alert.id), AUTO_DISMISS_MS)
  },

  dismiss(alertId: string): void {
    if (toasts.some((toast) => toast.id === alertId)) publish(toasts.filter((toast) => toast.id !== alertId))
  },

  clear(): void {
    if (toasts.length > 0) publish([])
  },

  subscribe(listener: Listener): () => void {
    listeners.add(listener)
    return () => listeners.delete(listener)
  },
}

export function useToasts(): Alert[] {
  return useSyncExternalStore(toastStore.subscribe, toastStore.get)
}
