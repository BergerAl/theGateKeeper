"use client"
import { PageGuard } from "./components/pageGuard";
import { StandingsTable } from "./components/standingsTable";
import { useHealthCheck } from "./common/useHealthCheck";
import { NavigationTab } from "@/store/features/userSlice";

export default function StandingsPage() {
  useHealthCheck();
  return (
    <PageGuard tab={NavigationTab.LeagueStandings}>
      <StandingsTable />
    </PageGuard>
  );
}
