import { createContext, type ReactNode, useContext } from 'react'
import type { SignedIn } from '@/api/platform'

export type Session = SignedIn & { company: string; can: (...anyOf: string[]) => boolean }
const Context = createContext<Session | null>(null)

export const SessionProvider = ({ me, company, children }: { me: SignedIn; company: string; children: ReactNode }) => (
  <Context.Provider value={{ ...me, company, can: (...any) => !any.length || any.some((p) => me.permissions.includes(p)) }}>{children}</Context.Provider>
)

/** Who is signed in. `can('people.edit')` decides which buttons are drawn; the server checks again. */
export function useSession(): Session {
  const s = useContext(Context)
  if (!s) throw new Error('Nobody is signed in')
  return s
}
