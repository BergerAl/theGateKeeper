"use client"
import { PageGuard } from "../components/pageGuard";

/** Every page below /admin needs the admin ability. */
export default function AdminLayout({ children }: { children: React.ReactNode }) {
  return <PageGuard requires="admin">{children}</PageGuard>;
}
