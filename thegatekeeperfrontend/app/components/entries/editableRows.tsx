import React, { useLayoutEffect, useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import IconButton from '@mui/material/IconButton';
import Typography from '@mui/material/Typography';
import AddIcon from '@mui/icons-material/Add';
import ArrowDownwardIcon from '@mui/icons-material/ArrowDownward';
import ArrowUpwardIcon from '@mui/icons-material/ArrowUpward';
import DeleteIcon from '@mui/icons-material/Delete';

interface EditableRowsProps<T extends { key: number }> {
    /** What one row is called, such as "step". */
    label: string;
    rows: T[];
    max: number;
    onChange: (rows: T[]) => void;
    createRow: () => T;
    isEmpty: (row: T) => boolean;
    /** The fields of a row. The buttons follow them. */
    renderFields: (row: T, index: number, change: (fields: Partial<T>) => void) => React.ReactNode;
}

/** Rows that can be added, removed and moved with the thumb. */
export function EditableRows<T extends { key: number }>({ label, rows, max, onChange, createRow, isEmpty, renderFields }: EditableRowsProps<T>) {
    const rootRef = useRef<HTMLDivElement>(null);
    const [removed, setRemoved] = useState<{ row: T, index: number }>();
    /** What to do with a row after it is drawn at its new place. */
    const next = useRef<{ key: number, top?: number, focus: 'up' | 'down' | 'field' | 'remove' | 'undo' }>(undefined);

    useLayoutEffect(() => {
        const wanted = next.current;
        next.current = undefined;
        if (wanted?.focus === 'undo') return rootRef.current?.querySelector<HTMLElement>('[data-undo]')?.focus();
        const row = wanted && rootRef.current?.querySelector(`[data-row="${wanted.key}"]`);
        if (!row) return;
        // The moved row stays under the thumb, so that a second tap moves the same one again.
        if (wanted.top !== undefined) window.scrollBy(0, row.getBoundingClientRect().top - wanted.top);
        const target = wanted.focus === 'field' ? row.querySelector<HTMLElement>('input, textarea')
            : wanted.focus === 'remove' ? row.querySelector<HTMLElement>('[data-remove]')
            : row.querySelector<HTMLElement>(`[data-move="${wanted.focus}"]:not(:disabled)`) ?? row.querySelector<HTMLElement>('[data-move]:not(:disabled)');
        target?.focus({ preventScroll: wanted.focus !== 'field' });
    }, [rows]);

    const move = (index: number, direction: 'up' | 'down') => {
        const row = rows[index];
        const others = rows.filter(other => other !== row);
        others.splice(direction === 'up' ? index - 1 : index + 1, 0, row);
        next.current = { key: row.key, top: rootRef.current?.querySelector(`[data-row="${row.key}"]`)?.getBoundingClientRect().top, focus: direction };
        onChange(others);
    };

    const insert = (row: T, index: number) => {
        next.current = { key: row.key, focus: 'field' };
        setRemoved(undefined);
        onChange([...rows.slice(0, index), row, ...rows.slice(index)]);
    };

    const remove = (row: T, index: number) => {
        // The focus stays near: on Undo, which takes the place of the row, or on the next row.
        const neighbour = rows[index + 1] ?? rows[index - 1];
        if (!isEmpty(row)) next.current = { key: row.key, focus: 'undo' };
        else if (neighbour) next.current = { key: neighbour.key, focus: 'remove' };
        setRemoved(isEmpty(row) ? undefined : { row, index });
        onChange(rows.filter(other => other !== row));
    };

    const undoBar = removed && (
        <Box role="status" sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', py: 1, borderBottom: 1, borderColor: 'divider' }}>
            <Typography variant="body2">Removed one {label}.</Typography>
            <Button data-undo onClick={() => insert(removed.row, Math.min(removed.index, rows.length))}>Undo</Button>
        </Box>
    );

    return (
        <Box ref={rootRef}>
            {rows.map((row, index) => <React.Fragment key={row.key}>
                {removed?.index === index && undoBar}
                <Box
                    data-row={row.key}
                    role="group"
                    aria-label={`${label} ${index + 1}`}
                    sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1, py: 1, borderBottom: 1, borderColor: 'divider' }}
                >
                    {renderFields(row, index, fields => onChange(rows.map(other => other === row ? { ...row, ...fields } : other)))}
                    <Box sx={{ display: 'flex', ml: 'auto' }}>
                        <IconButton data-move="up" aria-label={`Move ${label} ${index + 1} up`} disabled={index === 0} onClick={() => move(index, 'up')} sx={{ p: 1.25 }}><ArrowUpwardIcon /></IconButton>
                        <IconButton data-move="down" aria-label={`Move ${label} ${index + 1} down`} disabled={index === rows.length - 1} onClick={() => move(index, 'down')} sx={{ p: 1.25 }}><ArrowDownwardIcon /></IconButton>
                        <IconButton data-remove aria-label={`Remove ${label} ${index + 1}`} onClick={() => remove(row, index)} sx={{ p: 1.25 }}><DeleteIcon /></IconButton>
                    </Box>
                </Box>
            </React.Fragment>)}
            {removed && removed.index >= rows.length && undoBar}
            <Button startIcon={<AddIcon />} disabled={rows.length >= max} onClick={() => insert(createRow(), rows.length)} sx={{ mt: 1, minHeight: 44 }}>
                Add {label}
            </Button>
        </Box>
    );
}
