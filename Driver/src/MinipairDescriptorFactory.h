#pragma once
#include "Globals.h"

#include "EndpointMinipair.h"


class MinipairDescriptorFactory
{
private:
	static ENDPOINT_MINIPAIR m_MicrophoneTemplate;
	static ENDPOINT_MINIPAIR m_SpeakerTemplate;
	public:
	static void Describe(ENDPOINT_MINIPAIR& pair, bool capture, unsigned index);
};
