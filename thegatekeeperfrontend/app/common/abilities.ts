'use client';

import { useMemo } from 'react';
import { useAuth } from 'react-oidc-context';

/**
 * What the logged-in user may see and do in the UI.
 *
 * Only for showing and hiding things: the backend checks the same roles on every request,
 * so changing this in the browser grants nothing.
 */
export interface Abilities {
    isLoading: boolean;
    isAuthenticated: boolean;
    username: string | undefined;
    accessToken: string | undefined;
    /** Vote for registered users, see the user list and the voting results. */
    canUseMemberArea: boolean;
    /** Recipes and places. Extend this rule for group members; menu and pages follow it. */
    canUseCollections: boolean;
    /** Admin page: configuration, wheel, broadcasts, vote reset. */
    isAdmin: boolean;
}

export type Ability = 'member' | 'collections' | 'admin';

interface TokenPayload {
    realm_access?: { roles?: unknown };
    resource_access?: Record<string, { roles?: unknown } | undefined>;
}

function decodePayload(token: string): TokenPayload | null {
    try {
        const part = token.split('.')[1];
        if (!part) return null;
        const base64 = part.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(part.length / 4) * 4, '=');
        const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
        return JSON.parse(new TextDecoder().decode(bytes)) as TokenPayload;
    } catch {
        return null;
    }
}

function rolesOf(value: { roles?: unknown } | undefined): string[] {
    return Array.isArray(value?.roles) ? value.roles.filter((r): r is string => typeof r === 'string') : [];
}

/** Same rule as the backend Admin policy: realm role "Admin" or realm-management/realm-admin. */
export function isAdminToken(token: string | undefined): boolean {
    if (!token) return false;
    const payload = decodePayload(token);
    if (!payload) return false;
    return rolesOf(payload.realm_access).includes('Admin')
        || rolesOf(payload.resource_access?.['realm-management']).includes('realm-admin');
}

export function hasAbility(abilities: Abilities, ability: Ability): boolean {
    switch (ability) {
        case 'member': return abilities.canUseMemberArea;
        case 'collections': return abilities.canUseCollections;
        case 'admin': return abilities.isAdmin;
    }
}

export function useAbilities(): Abilities {
    const auth = useAuth();
    const accessToken = auth.user?.access_token;
    const username = auth.user?.profile?.preferred_username as string | undefined;

    return useMemo(() => {
        const isAdmin = auth.isAuthenticated && isAdminToken(accessToken);
        return {
            isLoading: auth.isLoading,
            isAuthenticated: auth.isAuthenticated,
            username,
            accessToken,
            canUseMemberArea: auth.isAuthenticated,
            canUseCollections: isAdmin,
            isAdmin,
        };
    }, [auth.isLoading, auth.isAuthenticated, username, accessToken]);
}
