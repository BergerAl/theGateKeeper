import React from 'react';
import { useAuth } from 'react-oidc-context';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import { EntryError } from '@/store/entryCalls';
import { loginReturnState } from '../../common/loginReturn';

interface EntryProblemProps {
    error: EntryError;
    /** Without it only the message is shown. */
    onRetry?: () => void;
    /** Runs before the login leaves the page. */
    beforeLogin?: () => void;
    children?: React.ReactNode;
}

/** Says why a call failed and offers what helps: a login after an expired session, otherwise another try. */
export const EntryProblem: React.FC<EntryProblemProps> = ({ error, onRetry, beforeLogin, children }) => {
    const auth = useAuth();
    const login = () => {
        beforeLogin?.();
        auth.signinRedirect({ state: loginReturnState() });
    };

    return (
        <Alert
            severity="error"
            sx={{ my: 1, alignItems: 'center' }}
            action={error.status === 401
                ? <Button color="inherit" onClick={login}>Login</Button>
                : onRetry && <Button color="inherit" onClick={onRetry} sx={{ whiteSpace: 'nowrap' }}>Try again</Button>}
        >
            {error.message}{children}
        </Alert>
    );
};
