import { configureStore } from '@reduxjs/toolkit'
import viewStateSlice from './features/baseComponentsSlice'
import userSlice from './features/userSlice'
import groupsSlice from './features/groupsSlice'
import feedbackSlice from './features/feedbackSlice'

export const makeStore = () => {
  return configureStore({
    reducer: {
        viewStateSlice: viewStateSlice,
        userSlice: userSlice,
        groupsSlice: groupsSlice,
        feedbackSlice: feedbackSlice
    }
  })
}

// Infer the type of makeStore
export type AppStore = ReturnType<typeof makeStore>
// Infer the `RootState` and `AppDispatch` types from the store itself
export type RootState = ReturnType<AppStore['getState']>
export type AppDispatch = AppStore['dispatch']
