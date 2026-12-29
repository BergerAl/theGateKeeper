"use client"
import AdminPanel from "../components/adminControl";
import { GroupManagement } from "../components/groupManagement";

export default function AdminPage() {
  return (
    <>
      <AdminPanel />
      <GroupManagement />
    </>
  );
}
