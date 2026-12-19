import * as authApi from '../features/auth/api';
import * as callsApi from '../features/calls/api';
import * as promptsApi from '../features/prompts/api';
import * as queueApi from '../features/queue/api';
import { createEngineStore } from '../shared/store/engineStore';
import { applyTheme, getTheme } from './theme';

export const engineStore = createEngineStore({
  api: {
    login: authApi.login,
    getMe: authApi.getMe,
    activate: authApi.activate,
    setCompany: authApi.setCompany,
    setExtension: authApi.setExtension,
    setPause: authApi.setPause,
    listCases: queueApi.listCases,
    assignCase: queueApi.assignCase,
    startOutbound: callsApi.startOutbound,
    hangupCall: callsApi.hangupCall,
    linkCallCase: callsApi.linkCallCase,
    dismissCallWaiting: promptsApi.dismissCallWaiting,
    answerPrompt: promptsApi.answerPrompt,
  },
  getTheme,
  applyTheme,
});
