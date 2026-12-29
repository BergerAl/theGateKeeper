import type { Metadata, Viewport } from "next";
import { hidePageInWrongTheme } from "@/store/themeStorage";
import Providers from "./providers";

export const metadata: Metadata = {
  title: "The GateKeeper",
  manifest: "/manifest.json",
  description: "Track League of Legends standings, voting, and live game data for your group.",
  icons: { apple: "/images/clown.png" },
  openGraph: {
    title: "The GateKeeper",
    description: "Track League of Legends standings, voting, and live game data for your group.",
    url: "https://bergeral.me",
  },
};

export const viewport: Viewport = {
  themeColor: "#1976d2",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    // The script changes the style of <html> before React starts.
    <html lang="en" suppressHydrationWarning>
      <body>
        <script dangerouslySetInnerHTML={{ __html: hidePageInWrongTheme }} />
        <Providers>{children}</Providers>
      </body>
    </html>
  );
}
