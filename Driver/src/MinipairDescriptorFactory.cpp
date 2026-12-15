#include "MinipairDescriptorFactory.h"
#include "MicrophoneWaveProperties.h"
#include "MicrophoneTopologyPropertiesh.h"

#include "SpeakerWaveProperties.h"
#include "SpeakerTopologyProperties.h"


#include "MiniportTopology.h"

ENDPOINT_MINIPAIR MinipairDescriptorFactory::m_MicrophoneTemplate =
{
	DeviceType::CaptureDevice,
	L"TopologyCapture-0",                       // make sure this or the template name matches with KSNAME_TopologyMicIn in the inf's [Strings] section
	L"TopologyCaptureTemplate",                                   // optional template name
	MiniportTopology::Create,
	&MicInTopoMiniportFilterDescriptor,
	0, NULL,                                // Interface properties
	L"WaveCapture-0",                           // make sure this or the template name matches with KSNAME_WaveMicIn in the inf's [Strings] section
	L"WaveCaptureTemplate",                                   // optional template name
	MiniportWaveRT::Create,
	&MicInWaveMiniportFilterDescriptor,
	0, NULL,                                // Interface properties
	MICIN_DEVICE_MAX_CHANNELS,
	MicInPinDeviceFormatsAndModes,
	SIZEOF_ARRAY(MicInPinDeviceFormatsAndModes),
	MicInTopologyPhysicalConnections,
	SIZEOF_ARRAY(MicInTopologyPhysicalConnections),
	ENDPOINT_FLAG_NONE,
	NULL, 0, NULL,                          // audio module settings.
};

ENDPOINT_MINIPAIR MinipairDescriptorFactory::m_SpeakerTemplate =
{
	DeviceType::RenderDevice,
	L"TopologyRender-0",            // make sure this or the template name matches with KSNAME_TopologySpeakerHeadphone in the inf's [Strings] section
	L"TopologyRenderTemplate",                                   // optional template name
	MiniportTopology::Create,
	&SpeakerTopoMiniportFilterDescriptor,
	0, NULL,                                // Interface properties
	L"WaveRender-0",                // make sure this or the template name matches with KSNAME_WaveSpeakerHeadphone in the inf's [Strings] section
	L"WaveRenderTemplate",                                   // optional template name
	MiniportWaveRT::Create,
	&SpeakerWaveMiniportFilterDescriptor,
	0, NULL,                                // Interface properties
	SPEAKER_DEVICE_MAX_CHANNELS,
	SpeakerPinDeviceFormatsAndModes,
	SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
	SpeakerTopologyPhysicalConnections,
	SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
	ENDPOINT_FLAG_NONE,
	NULL, 0, NULL,
};

void MinipairDescriptorFactory::Describe(ENDPOINT_MINIPAIR& pair, bool capture, unsigned index)
{
    static WCHAR wave[8][24] = { L"WaveIn0", L"WaveOut0", L"WaveIn1", L"WaveOut1",
                                 L"WaveIn2", L"WaveOut2", L"WaveIn3", L"WaveOut3" };
    static WCHAR topo[8][24] = { L"TopoIn0", L"TopoOut0", L"TopoIn1", L"TopoOut1",
                                 L"TopoIn2", L"TopoOut2", L"TopoIn3", L"TopoOut3" };
    pair = capture ? m_MicrophoneTemplate : m_SpeakerTemplate;
    pair.WaveName = wave[index];
    pair.TopoName = topo[index];
    pair.TemplateTopoName = pair.TemplateWaveName = nullptr;
}
