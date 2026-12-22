"use client"
import { PageGuard } from "../components/pageGuard";
import { KeycloakUsersTab } from "../components/keycloakUsersTab";
import { NavigationTab } from "@/store/features/userSlice";
import { useAbilities } from "../common/abilities";

export default function UsersPage() {
  const { accessToken, username } = useAbilities();
  return (
    <PageGuard tab={NavigationTab.KeycloakUsers} requires="member">
      <KeycloakUsersTab accessToken={accessToken} currentUsername={username} />
    </PageGuard>
  );
}
