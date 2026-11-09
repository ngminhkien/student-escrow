import { useEffect, useState } from "react";
import type { AccountingRole } from "../domain/types";
import { getAccountingRole } from "../services/accounting";

// The Accountant is named in server configuration, so the workspace asks instead of guessing from the email.
export function useAccountingRole(token: string): AccountingRole | null {
  const [state, setState] = useState<{ token: string; role: AccountingRole } | null>(null);
  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();
    getAccountingRole(token, controller.signal).then(role => setState({ token, role })).catch(() => undefined);
    return () => controller.abort();
  }, [token]);
  return state?.token === token ? state.role : null;
}
