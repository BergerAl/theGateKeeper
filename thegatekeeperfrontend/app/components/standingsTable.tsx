'use client';

import React from 'react';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableContainer from '@mui/material/TableContainer';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import Paper from '@mui/material/Paper';
import Button from '@mui/material/Button';
import { useAppDispatch, useAppSelector } from '@/store/hooks';
import { voteForUser } from '@/store/backEndCalls';
import { setUserNameSelection } from '@/store/features/baseComponentsSlice';

/** The league standings with the public vote buttons. */
export const StandingsTable: React.FC = () => {
    const users = useAppSelector(state => state.viewStateSlice.frontEndInfo);
    const votingDisabled = useAppSelector(state => state.viewStateSlice.appConfiguration.votingDisabled);
    const gateKeeperName = useAppSelector(state => state.viewStateSlice.gateKeeperInfo.name);
    const dispatch = useAppDispatch();

    return (
        <TableContainer component={Paper}>
            <Table sx={{ minWidth: 650 }} aria-label="league standings">
                <TableHead>
                    <TableRow>
                        <TableCell>Name</TableCell>
                        <TableCell align="right">Tier</TableCell>
                        <TableCell align="right">Rank</TableCell>
                        <TableCell align="right">LeaguePoints</TableCell>
                        <TableCell align="right">Played Games</TableCell>
                        <TableCell align="right">VOTE NOW!</TableCell>
                    </TableRow>
                </TableHead>
                <TableBody>
                    {users.map((row) => (
                        <TableRow
                            key={row.name}
                            sx={{ '&:last-child td, &:last-child th': { border: 0 }, backgroundColor: row.name == gateKeeperName ? "#FF474C" : "default" }}
                        >
                            <TableCell
                                component="th"
                                scope="row"
                                onPointerDown={() => dispatch(setUserNameSelection(row.name))}
                                sx={{ cursor: 'pointer', position: 'relative', userSelect: 'none', transition: 'background 0.2s' }}
                            >
                                {row.name}
                            </TableCell>
                            <TableCell align="right">{row.tier}</TableCell>
                            <TableCell align="right">{row.rank}</TableCell>
                            <TableCell align="right">{row.leaguePoints}</TableCell>
                            <TableCell align="right">{row.playedGames}</TableCell>
                            <TableCell align="right">
                                <Button
                                    onPointerDown={() => dispatch(voteForUser(row.name))}
                                    disabled={row.voting.isBlocked || votingDisabled}
                                    variant="contained"
                                >
                                    {"Vote"}
                                </Button>
                            </TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
        </TableContainer>
    );
};
