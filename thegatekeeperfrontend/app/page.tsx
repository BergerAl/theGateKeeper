"use client"
import { PageGuard } from "./components/pageGuard";
import { StandingsTable } from "./components/standingsTable";
import { NavigationTab } from "@/store/features/userSlice";

export default function StandingsPage() {
  return (
    <PageGuard tab={NavigationTab.LeagueStandings}>
      <StandingsTable />
    </PageGuard>
  );
}
